using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace McDownloader
{
    /// <summary>
    /// 离线/在线自检：不安装游戏、不启动游戏，只验证下载器的解析与下载逻辑。
    /// 只下载清单、资源索引和几个小文件（合计约 1MB）。
    /// </summary>
    internal static class SelfTest
    {
        private static int pass;
        private static int fail;
        private static string workDir;

        private static int Main(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }

            // 集成测试入口：selftest.exe --install <版本> <目录> [loader] [loader版本]
            // 走完整安装流程，但绝不启动游戏。
            if (args.Length >= 3 && args[0] == "--install")
            {
                string loader = args.Length >= 4 ? args[3] : "vanilla";
                string loaderVer = args.Length >= 5 ? args[4] : null;
                string source = args.Length >= 6 ? args[5] : "auto";
                bool api = args.Length >= 7 && string.Equals(args[6], "api", StringComparison.OrdinalIgnoreCase);
                return RunInstall(args[1], args[2], loader, loaderVer, source, api);
            }

            // OptiFine 下载测试：selftest.exe --optifine <游戏版本> [保存目录]
            // 只下载安装器并校验文件头，不打开 GUI、不安装、不启动游戏。
            if (args.Length >= 2 && args[0] == "--optifine")
            {
                string dir = args.Length >= 3 ? args[2]
                    : Path.Combine(Path.GetTempPath(), "mcdl_optifine_test");
                return RunOptiFine(args[1], dir);
            }

            // Java 探测查看：selftest.exe --javas [安装目录]
            // 列出所有能找到的 Java，并显示各个大版本需求会选中哪一个。
            if (args.Length >= 1 && args[0] == "--javas")
            {
                string dir = args.Length >= 2 ? args[1] : null;
                return RunJavaList(dir);
            }

            Console.WriteLine("Minecraft 下载器自检");
            Console.WriteLine("====================");
            Console.WriteLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Console.WriteLine();

            workDir = Path.Combine(Path.GetTempPath(), "mcdl_selftest_" + Process.GetCurrentProcess().Id);
            Directory.CreateDirectory(workDir);

            try
            {
                RunAsync(args).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.WriteLine();
                Console.WriteLine("自检过程异常: " + ex);
                fail++;
            }
            finally
            {
                try { Directory.Delete(workDir, true); } catch { }
            }

            Console.WriteLine();
            Console.WriteLine("====================");
            Console.WriteLine(string.Format("通过 {0}，失败 {1}", pass, fail));

            return fail == 0 ? 0 : 1;
        }

        /// <summary>
        /// 完整安装测试：真的按安装流程下载到指定目录，但不启动游戏。
        /// </summary>
        private static int RunJavaList(string dir)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }

            Console.WriteLine("Java 探测结果");
            Console.WriteLine("====================");
            if (!string.IsNullOrEmpty(dir)) Console.WriteLine("安装目录: " + dir);
            Console.WriteLine();

            IList<string> list = Downloader.ListJavas(dir);
            if (list.Count == 0)
            {
                Console.WriteLine("一个都没找到。");
            }
            else
            {
                foreach (string exe in list)
                {
                    int major = Downloader.ReadJavaMajor(exe);
                    string desc = Downloader.DescribeJava(exe);
                    Console.WriteLine("  [" + (major > 0 ? major.ToString() : "?") + "] " + exe);
                    if (desc != null) Console.WriteLine("        " + desc);
                }
            }

            Console.WriteLine();
            Console.WriteLine("按需求挑选（最低满足版本）:");
            foreach (int need in new int[] { 8, 17, 21, 25 })
            {
                string chosen = Downloader.FindJavaExe(dir, need);
                Console.WriteLine("  需要 Java " + need + " -> " + (chosen ?? "（没有可用的）"));
            }

            Console.WriteLine();
            Console.WriteLine("界面上显示: " + (Downloader.DescribeJava(Downloader.FindJava(dir)) ?? "未检测到 Java"));
            return 0;
        }

        private static int RunOptiFine(string gameVersion, string dir)
        {
            Console.WriteLine("OptiFine 下载测试");
            Console.WriteLine("=================");

            try
            {
                Downloader d = new Downloader(Console.WriteLine);
                List<OptiFineInfo> list = d.GetOptiFineVersionsAsync(gameVersion,
                    CancellationToken.None).GetAwaiter().GetResult();

                if (list.Count == 0)
                {
                    Console.WriteLine("没有找到 " + gameVersion + " 的 OptiFine");
                    return 1;
                }

                Console.WriteLine("可用版本 " + list.Count + " 个，选最新的 " + list[0]);

                Directory.CreateDirectory(dir);
                string jar = d.DownloadOptiFineAsync(gameVersion, list[0],
                    CancellationToken.None).GetAwaiter().GetResult();

                FileInfo fi = new FileInfo(jar);
                bool ok = fi.Exists && fi.Length > 1024 * 1024;

                byte[] head = new byte[2];
                if (ok)
                {
                    using (FileStream fs = File.OpenRead(jar)) fs.Read(head, 0, 2);
                    ok = head[0] == (byte)'P' && head[1] == (byte)'K';
                }

                Console.WriteLine((ok ? "PASS" : "FAIL") + " 安装器下载  "
                    + fi.FullName + "  " + (fi.Length / 1048576.0).ToString("N1") + " MB");

                string java = Downloader.FindJavaExe(dir, 21);
                Console.WriteLine((java != null ? "PASS" : "FAIL") + " 找到可用 Java  "
                    + (java != null ? java : "未找到"));

                Console.WriteLine();
                Console.WriteLine(ok && java != null ? "RESULT: PASS" : "RESULT: FAIL");
                return ok && java != null ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL " + ex.Message);
                return 1;
            }
        }

        private static int RunInstall(string version, string dir, string loader, string loaderVer, string source,
            bool installApi)
        {
            Console.WriteLine("完整安装测试");
            Console.WriteLine("============");
            Console.WriteLine("版本: " + version);
            Console.WriteLine("目录: " + dir);
            Console.WriteLine("加载器: " + loader + (string.IsNullOrEmpty(loaderVer) ? "" : " " + loaderVer));
            Console.WriteLine("下载源: " + source);
            if (installApi) Console.WriteLine("Fabric API: 安装最新版（版本隔离）");
            Console.WriteLine();

            DateTime start = DateTime.UtcNow;
            int lastPercent = -1;
            string lastPhase = "";

            InstallOptions o = new InstallOptions();
            o.VersionId = version;
            o.TargetDir = dir;
            o.Source = string.Equals(source, "mirror", StringComparison.OrdinalIgnoreCase) ? SourceMode.Mirror
                : (string.Equals(source, "official", StringComparison.OrdinalIgnoreCase) ? SourceMode.Official : SourceMode.Auto);
            o.InstallFabric = false;
            o.Loader = ParseLoader(loader);
            o.LoaderVersion = loaderVer;
            o.OpenOptiFineInstaller = false;
            o.VersionIsolation = true;
            if (installApi)
            {
                List<string> apis = new Downloader(null).GetFabricApiVersionsAsync(version,
                    CancellationToken.None).GetAwaiter().GetResult();
                if (apis.Count > 0) o.FabricApiVersion = apis[0];
            }
            o.Token = CancellationToken.None;
            o.Log = delegate (string s) { Console.WriteLine("  " + s); };
            o.Status = delegate (string s) { };
            o.Progress = new Progress<ProgressInfo>(delegate (ProgressInfo p)
            {
                int pct = p.Total > 0 ? p.Done * 100 / p.Total : -1;
                if (p.Phase != lastPhase || (pct >= 0 && pct / 10 != lastPercent / 10))
                {
                    if (pct >= 0) Console.WriteLine(string.Format("  [{0}] {1}/{2} ({3}%)", p.Phase, p.Done, p.Total, pct));
                    else Console.WriteLine("  [" + p.Phase + "]");
                }
                lastPhase = p.Phase;
                if (pct >= 0) lastPercent = pct;
            });

            try
            {
                new Downloader(delegate (string s) { Console.WriteLine("  " + s); })
                    .InstallAsync(o).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.WriteLine();
                Console.WriteLine("FAIL " + ex);
                return 1;
            }

            Console.WriteLine();
            Console.WriteLine(string.Format("耗时 {0:N1} 秒", (DateTime.UtcNow - start).TotalSeconds));

            // 结构核对
            string versionDir = Path.Combine(dir, "versions", version);
            string jsonPath = Path.Combine(versionDir, version + ".json");
            string jarPath = Path.Combine(versionDir, version + ".jar");

            bool ok = true;
            ok &= Report("版本 JSON", File.Exists(jsonPath), jsonPath);
            ok &= Report("游戏本体 jar", File.Exists(jarPath), jarPath);
            ok &= Report("依赖库目录", Directory.Exists(Path.Combine(dir, "libraries")), "");
            ok &= Report("资源目录", Directory.Exists(Path.Combine(dir, "assets", "objects")), "");

            if (File.Exists(jsonPath))
            {
                VersionJson vj = Downloader.ParseJson<VersionJson>(File.ReadAllText(jsonPath));
                ok &= Report("JSON 可回读", vj != null && vj.id == version, vj != null ? vj.id : "null");

                List<LibraryFile> libs = Downloader.ResolveLibraries(vj);
                int missing = 0;
                foreach (LibraryFile lib in libs)
                {
                    string p = Path.Combine(dir, "libraries", lib.Path.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(p)) missing++;
                    else if (!string.IsNullOrEmpty(lib.Sha1) && !Downloader.VerifySha1(p, lib.Sha1)) missing++;
                }
                ok &= Report("依赖库完整", missing == 0, libs.Count + " 个，缺失/损坏 " + missing);

                List<LibraryFile> natives = libs.Where(x => x.Extract).ToList();
                int dll = 0;
                string nativesDir = Path.Combine(versionDir, "natives");
                if (Directory.Exists(nativesDir)) dll = Directory.GetFiles(nativesDir, "*.dll", SearchOption.AllDirectories).Length;
                ok &= Report("原生库已解压", natives.Count == 0 || dll > 0, natives.Count + " 个原生库，dll " + dll);

                if (vj.downloads != null && vj.downloads.client != null && File.Exists(jarPath))
                {
                    ok &= Report("本体 SHA1", Downloader.VerifySha1(jarPath, vj.downloads.client.sha1), "");
                }

                if (vj.assetIndex != null)
                {
                    string idx = Path.Combine(dir, "assets", "indexes", vj.assetIndex.id + ".json");
                    ok &= Report("资源索引", File.Exists(idx) && Downloader.VerifySha1(idx, vj.assetIndex.sha1), vj.assetIndex.id);

                    if (File.Exists(idx))
                    {
                        AssetIndexFile index = Downloader.ParseJson<AssetIndexFile>(File.ReadAllText(idx));
                        int total = 0, bad = 0;
                        long bytes = 0;
                        foreach (AssetObjectInfo a in index.objects.Values)
                        {
                            total++;
                            string p = Path.Combine(dir, "assets", "objects", a.hash.Substring(0, 2), a.hash);
                            if (!File.Exists(p)) { bad++; continue; }
                            FileInfo fi = new FileInfo(p);
                            bytes += fi.Length;
                            if (fi.Length != a.size) bad++;
                        }
                        ok &= Report("资源文件完整", bad == 0,
                            string.Format("{0} 个，缺失/大小不符 {1}，{2:N1} MB", total, bad, bytes / 1048576.0));
                    }
                }
            }

            // 加载器目录核对
            if (o.Loader != LoaderKind.Vanilla)
            {
                string expect = o.Loader == LoaderKind.Fabric ? "-Fabric "
                    : (o.Loader == LoaderKind.Forge ? "-Forge_" : "-NeoForge_");

                bool found = false;
                string versionsDir = Path.Combine(dir, "versions");
                if (Directory.Exists(versionsDir))
                {
                    foreach (string d in Directory.GetDirectories(versionsDir))
                    {
                        if (Path.GetFileName(d).IndexOf(expect, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            found = true;
                            break;
                        }
                    }
                }

                ok &= Report("加载器版本目录", found, expect + "*");

                if (installApi && !string.IsNullOrEmpty(o.FabricApiVersion))
                {
                    string apiName = "fabric-api-" + o.FabricApiVersion + ".jar";
                    string versionMods = null;
                    foreach (string d in Directory.GetDirectories(versionsDir))
                    {
                        string candidate = Path.Combine(d, "mods", apiName);
                        if (File.Exists(candidate)) versionMods = candidate;
                    }

                    ok &= Report("Fabric API 在版本隔离目录", versionMods != null,
                        versionMods != null ? versionMods : "没在 versions\\*\\mods 里找到 " + apiName);
                }
            }

            Console.WriteLine();
            Console.WriteLine(ok ? "RESULT: PASS" : "RESULT: FAIL");
            return ok ? 0 : 1;
        }

        private static LoaderKind ParseLoader(string s)
        {
            if (string.Equals(s, "fabric", StringComparison.OrdinalIgnoreCase)) return LoaderKind.Fabric;
            if (string.Equals(s, "forge", StringComparison.OrdinalIgnoreCase)) return LoaderKind.Forge;
            if (string.Equals(s, "neoforge", StringComparison.OrdinalIgnoreCase)) return LoaderKind.NeoForge;
            return LoaderKind.Vanilla;
        }

        private static bool Report(string name, bool ok, string detail)
        {
            Console.WriteLine(string.Format("  {0} {1}{2}", ok ? "PASS" : "FAIL", name,
                string.IsNullOrEmpty(detail) ? "" : "  — " + detail));
            return ok;
        }

        private static async Task RunAsync(string[] args)
        {
            bool online = !(args.Length > 0 && args[0] == "--offline");

            TestMavenToPath();
            TestRules();
            TestMirrorize();
            TestExtractNatives();

            if (!online)
            {
                Console.WriteLine();
                Console.WriteLine("（--offline：跳过联网测试）");
                return;
            }

            Downloader d = new Downloader(delegate (string s) { Console.WriteLine("    " + s); });
            CancellationToken ct = CancellationToken.None;

            // ---- 1. 版本清单 ----
            Section("版本清单");
            VersionManifest manifest = null;
            try
            {
                manifest = await d.GetManifestAsync(SourceMode.Auto, ct);
                Check("清单解析成功", manifest != null && manifest.versions != null && manifest.versions.Count > 100,
                    "版本数 " + (manifest != null && manifest.versions != null ? manifest.versions.Count : 0));
            }
            catch (Exception ex)
            {
                Check("清单解析成功", false, ex.Message);
                return;
            }

            VersionEntry entry = manifest.versions.FirstOrDefault(v => v.id == "26.2");
            if (entry == null) entry = manifest.versions.FirstOrDefault(v => v.type == "release");
            Check("找到目标版本", entry != null, entry != null ? entry.id : "none");
            if (entry == null) return;

            // ---- 2. 版本 JSON ----
            Section("版本信息 " + entry.id);
            VersionBundle bundle = null;
            try
            {
                bundle = await d.GetVersionJsonAsync(entry, ct);
            }
            catch (Exception ex)
            {
                Check("版本 JSON 获取", false, ex.Message);
                return;
            }

            VersionJson vj = bundle.Json;
            Check("id 与请求一致", vj.id == entry.id, vj.id);
            Check("mainClass 存在", !string.IsNullOrEmpty(vj.mainClass), vj.mainClass);
            Check("client.jar 信息完整",
                vj.downloads != null && vj.downloads.client != null
                && !string.IsNullOrEmpty(vj.downloads.client.url)
                && !string.IsNullOrEmpty(vj.downloads.client.sha1)
                && vj.downloads.client.size > 1000000,
                vj.downloads != null && vj.downloads.client != null
                    ? string.Format("{0:N1} MB  sha1={1}", vj.downloads.client.size / 1048576.0,
                        Short(vj.downloads.client.sha1))
                    : "缺失");
            Check("资源索引信息完整",
                vj.assetIndex != null && !string.IsNullOrEmpty(vj.assetIndex.url)
                && !string.IsNullOrEmpty(vj.assetIndex.sha1) && vj.assetIndex.size > 0,
                vj.assetIndex != null ? vj.assetIndex.id + " size=" + vj.assetIndex.size : "缺失");
            Check("Java 组件信息", vj.javaVersion != null && !string.IsNullOrEmpty(vj.javaVersion.component),
                vj.javaVersion != null ? vj.javaVersion.component + " (major " + vj.javaVersion.majorVersion + ")" : "缺失");

            // ---- 3. 依赖库 ----
            Section("依赖库");
            List<LibraryFile> libs = Downloader.ResolveLibraries(vj);
            Check("库列表非空", libs.Count > 0, libs.Count + " 个");

            List<LibraryFile> natives = libs.Where(x => x.Extract).ToList();
            Check("识别到 Windows 原生库", natives.Count > 0, natives.Count + " 个");

            bool badUrl = false;
            bool badPath = false;
            bool badNativeName = false;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool duplicate = false;

            foreach (LibraryFile lib in libs)
            {
                if (string.IsNullOrEmpty(lib.Url) || lib.Url.IndexOf("://", StringComparison.Ordinal) < 0) badUrl = true;
                if (string.IsNullOrEmpty(lib.Path) || lib.Path.IndexOf("..", StringComparison.Ordinal) >= 0
                    || !lib.Path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)) badPath = true;

                if (lib.Extract)
                {
                    if (lib.Name.IndexOf("arm", StringComparison.OrdinalIgnoreCase) >= 0) badNativeName = true;
                    if (lib.Name.IndexOf("natives-windows", StringComparison.OrdinalIgnoreCase) < 0) badNativeName = true;
                }

                if (!seen.Add(lib.Path)) duplicate = true;
            }

            Check("所有库 URL 合法", !badUrl, "");
            Check("所有库路径合法", !badPath, "");
            Check("原生库筛选正确", !badNativeName,
                natives.Count > 0 ? string.Join(", ", natives.Take(4).Select(x => x.Name).ToArray()) : "");
            Check("库路径无重复", !duplicate, "");

            LibraryFile sample = libs
                .Where(x => !x.Extract && x.Size > 0 && x.Size < 300000 && !string.IsNullOrEmpty(x.Sha1))
                .OrderBy(x => x.Size)
                .FirstOrDefault();

            if (sample == null)
                Check("找到小文件样本", false, "");
            else
            {
                string dest = Path.Combine(workDir, sample.Path.Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    await d.DownloadFileAsync(sample.Url, Downloader.Mirrorize(sample.Url), dest,
                        sample.Sha1, sample.Size, ct);
                    Check("下载并校验 SHA1", File.Exists(dest) && Downloader.VerifySha1(dest, sample.Sha1),
                        Path.GetFileName(dest) + " " + sample.Size + "B");

                    FileInfo fi = new FileInfo(dest);
                    DateTime stamp = fi.LastWriteTimeUtc;
                    await d.DownloadFileAsync(sample.Url, Downloader.Mirrorize(sample.Url), dest,
                        sample.Sha1, sample.Size, ct);
                    Check("已存在时跳过（不重下）", fi.LastWriteTimeUtc == stamp, "");
                }
                catch (Exception ex)
                {
                    Check("下载并校验 SHA1", false, ex.Message);
                }

                // 镜像地址可下载
                string mirror = Downloader.Mirrorize(sample.Url);
                if (mirror == null)
                {
                    Check("镜像地址映射", false, "无镜像映射");
                }
                else
                {
                    string mdest = Path.Combine(workDir, "mirror_test.bin");
                    try
                    {
                        await d.DownloadFileAsync(mirror, null, mdest, sample.Sha1, sample.Size, ct);
                        Check("镜像下载可用", Downloader.VerifySha1(mdest, sample.Sha1), Short(mirror));
                    }
                    catch (Exception ex)
                    {
                        Check("镜像下载可用", false, ex.Message);
                    }
                }
            }

            // ---- 4. 资源索引 ----
            Section("资源文件");
            if (vj.assetIndex == null)
            {
                Check("资源索引", false, "版本没有 assetIndex");
            }
            else
            {
                string idx = Path.Combine(workDir, "assets_index.json");
                try
                {
                    await d.DownloadFileAsync(vj.assetIndex.url, null, idx,
                        vj.assetIndex.sha1, vj.assetIndex.size, ct);
                    Check("索引文件校验", File.Exists(idx) && Downloader.VerifySha1(idx, vj.assetIndex.sha1),
                        string.Format("{0:N1} KB", new FileInfo(idx).Length / 1024.0));

                    AssetIndexFile index = Downloader.ParseJson<AssetIndexFile>(File.ReadAllText(idx, Encoding.UTF8));
                    int count = index.objects != null ? index.objects.Count : 0;
                    Check("索引解析", count > 100, count + " 个对象");

                    AssetObjectInfo obj = index.objects.Values.FirstOrDefault(x => x.size > 0 && x.size < 20000);
                    if (obj != null)
                    {
                        string rel = obj.hash.Substring(0, 2) + "/" + obj.hash;
                        string target = Path.Combine(workDir, "assets", rel.Replace('/', Path.DirectorySeparatorChar));
                        string mirror = Downloader.Mirrorize(Downloader.AssetBase + rel);
                        await d.DownloadFileAsync(Downloader.AssetBase + rel, mirror, target, obj.hash, obj.size, ct);
                        Check("资源文件下载", Downloader.VerifySha1(target, obj.hash), obj.size + "B");
                    }
                }
                catch (Exception ex)
                {
                    Check("索引文件校验", false, ex.Message);
                }
            }

            // ---- 5. Fabric ----
            Section("Fabric");
            try
            {
                string listUrl = "https://meta.fabricmc.net/v2/versions/loader/" + entry.id;
                string rawList = await d.GetTextWithRetryAsync(listUrl, 3, ct);
                List<FabricLoaderEntry> loads = Downloader.ParseJson<List<FabricLoaderEntry>>(rawList);
                FabricLoaderEntry pick = loads.FirstOrDefault(x => x.loader != null && x.loader.stable);
                if (pick == null) pick = loads.FirstOrDefault();

                Check("查询 loader 版本", pick != null && pick.loader != null,
                    pick != null && pick.loader != null ? pick.loader.version : "无");

                if (pick != null && pick.loader != null)
                {
                    string profileUrl = "https://meta.fabricmc.net/v2/versions/loader/"
                        + entry.id + "/" + pick.loader.version + "/profile/json";
                    string rawProfile = await d.GetTextWithRetryAsync(profileUrl, 3, ct);
                    VersionJson profile = Downloader.ParseJson<VersionJson>(rawProfile);
                    List<LibraryFile> flibs = Downloader.ResolveLibraries(profile);

                    Check("profile 可解析", profile != null && !string.IsNullOrEmpty(profile.id),
                        profile != null ? profile.id : "null");
                    Check("profile 继承原版", profile != null && profile.inheritsFrom == entry.id,
                        profile != null ? profile.inheritsFrom : "");
                    Check("Fabric 组件 URL", flibs.Count > 0 && flibs.All(x => x.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)),
                        flibs.Count + " 个");
                }
            }
            catch (Exception ex)
            {
                Check("Fabric 查询", false, ex.Message);
            }

            // ---- 6. 加载器版本列表 ----
            // 每一项单独 catch：某个源临时超时不应把后面的检查一起带掉。
            Section("加载器版本列表");

            try
            {
                List<LoaderVersionInfo> fabricVersions =
                    await d.GetLoaderVersionsAsync(LoaderKind.Fabric, entry.id, ct);
                Check("Fabric 版本列表", fabricVersions.Count > 0,
                    fabricVersions.Count + " 个" + (fabricVersions.Count > 0 ? "，最新 " + fabricVersions[0].Id : ""));
            }
            catch (Exception ex) { Check("Fabric 版本列表", false, ex.Message); }

            try
            {
                List<string> apiVersions = await d.GetFabricApiVersionsAsync(entry.id, ct);
                Check("Fabric API 版本列表", apiVersions.Count > 0,
                    apiVersions.Count + " 个" + (apiVersions.Count > 0 ? "，最新 " + apiVersions[0] : ""));
            }
            catch (Exception ex) { Check("Fabric API 版本列表", false, ex.Message); }

            try
            {
                List<LoaderVersionInfo> forgeVersions =
                    await d.GetLoaderVersionsAsync(LoaderKind.Forge, "1.21.1", ct);
                Check("Forge 版本列表", forgeVersions.Count > 0,
                    forgeVersions.Count + " 个" + (forgeVersions.Count > 0 ? "，最新 " + forgeVersions[0].Id : ""));
            }
            catch (Exception ex) { Check("Forge 版本列表", false, ex.Message); }

            try
            {
                List<LoaderVersionInfo> neoVersions =
                    await d.GetLoaderVersionsAsync(LoaderKind.NeoForge, "1.21.1", ct);
                Check("NeoForge 版本列表", neoVersions.Count > 0,
                    neoVersions.Count + " 个" + (neoVersions.Count > 0 ? "，最新 " + neoVersions[0].Id : ""));
            }
            catch (Exception ex) { Check("NeoForge 版本列表", false, ex.Message); }

            try
            {
                List<OptiFineInfo> ofVersions = await d.GetOptiFineVersionsAsync("1.21.1", ct);
                Check("OptiFine 版本列表", ofVersions.Count > 0,
                    ofVersions.Count + " 个" + (ofVersions.Count > 0 ? "，最新 " + ofVersions[0] : ""));
            }
            catch (Exception ex) { Check("OptiFine 版本列表", false, ex.Message); }

            // ---- 7. Java 检测 ----
            Section("环境");
            string java = Downloader.FindJava(null);
            Check("检测到 Java", java != null, java != null ? java : "未找到（不影响下载）");
            if (java != null)
            {
                string desc = Downloader.DescribeJava(java);
                Check("读取 Java 版本", desc != null, desc != null ? desc : "release 文件缺失");

                int major = Downloader.ReadJavaMajor(java);
                Check("解析 Java 大版本", major > 0, "major " + major);

                string java21 = Downloader.FindJavaExe(null, 21);
                Check("按所需版本选 Java", java21 != null, java21 != null ? java21 : "未找到 Java 21+");
            }
        }

        // --------------------------------------------------------------
        // 离线单元测试
        // --------------------------------------------------------------

        private static void TestMavenToPath()
        {
            Section("坐标转换");
            Check("普通坐标",
                Downloader.MavenToPath("net.fabricmc:fabric-loader:0.16.9")
                    == "net/fabricmc/fabric-loader/0.16.9/fabric-loader-0.16.9.jar", "");
            Check("带 classifier",
                Downloader.MavenToPath("org.example:demo:1.0:natives-windows")
                    == "org/example/demo/1.0/demo-1.0-natives-windows.jar", "");
            Check("非法坐标返回 null", Downloader.MavenToPath("bad") == null, "");
        }

        private static void TestRules()
        {
            Section("规则判定");

            List<RuleInfo> allowWindows = new List<RuleInfo>();
            allowWindows.Add(new RuleInfo { action = "allow", os = new Dictionary<string, string> { { "name", "windows" } } });
            Check("仅 Windows 允许", Downloader.IsAllowed(allowWindows), "");

            List<RuleInfo> denyWindows = new List<RuleInfo>();
            denyWindows.Add(new RuleInfo { action = "allow" });
            denyWindows.Add(new RuleInfo { action = "disallow", os = new Dictionary<string, string> { { "name", "windows" } } });
            Check("Windows 被排除", !Downloader.IsAllowed(denyWindows), "");

            List<RuleInfo> armOnly = new List<RuleInfo>();
            armOnly.Add(new RuleInfo { action = "allow", os = new Dictionary<string, string> { { "name", "windows" }, { "arch", "arm64" } } });
            Check("ARM 专用库被排除", !Downloader.IsAllowed(armOnly), "");

            List<RuleInfo> feature = new List<RuleInfo>();
            feature.Add(new RuleInfo { action = "allow", features = new Dictionary<string, bool> { { "has_custom_resolution", true } } });
            Check("可选特性库被排除", !Downloader.IsAllowed(feature), "");

            Check("无规则默认允许", Downloader.IsAllowed(null), "");
        }

        private static void TestMirrorize()
        {
            Section("镜像地址改写");
            Check("依赖库改写",
                Downloader.Mirrorize("https://libraries.minecraft.net/com/example/a/1/a-1.jar")
                    == "https://bmclapi2.bangbang93.com/libraries/com/example/a/1/a-1.jar", "");
            Check("资源文件改写",
                Downloader.Mirrorize("https://resources.download.minecraft.net/ab/abcdef")
                    == "https://bmclapi2.bangbang93.com/assets/ab/abcdef", "");
            Check("未知地址不改写",
                Downloader.Mirrorize("https://example.com/x.jar") == null, "");
            Check("已是镜像不改写",
                Downloader.Mirrorize("https://bmclapi2.bangbang93.com/libraries/x.jar") == null, "");
        }

        private static void TestExtractNatives()
        {
            Section("原生库解压");
            string zipPath = Path.Combine(workDir, "natives_test.jar");
            string outDir = Path.Combine(workDir, "natives_out");

            try
            {
                using (FileStream fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
                using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    WriteEntry(zip, "lwjgl.dll", "dll-bytes");
                    WriteEntry(zip, "META-INF/MANIFEST.MF", "ignore-me");
                }

                Downloader.ExtractNatives(zipPath, outDir);

                Check("解压 dll", File.Exists(Path.Combine(outDir, "lwjgl.dll")), "");
                Check("跳过 META-INF", !File.Exists(Path.Combine(outDir, "META-INF", "MANIFEST.MF")), "");
            }
            catch (Exception ex)
            {
                Check("原生库解压", false, ex.Message);
            }
        }

        private static void WriteEntry(ZipArchive zip, string name, string content)
        {
            ZipArchiveEntry e = zip.CreateEntry(name);
            using (Stream s = e.Open())
            {
                byte[] b = Encoding.UTF8.GetBytes(content);
                s.Write(b, 0, b.Length);
            }
        }

        // --------------------------------------------------------------
        // 输出
        // --------------------------------------------------------------

        private static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine("[" + title + "]");
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) pass++; else fail++;

            Console.WriteLine(string.Format("  {0} {1}{2}",
                ok ? "PASS" : "FAIL",
                name,
                string.IsNullOrEmpty(detail) ? "" : "  — " + detail));
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 16 ? s : s.Substring(0, 16) + "…";
        }
    }
}
