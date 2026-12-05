using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace McDownloader
{
    public enum SourceMode { Auto = 0, Official = 1, Mirror = 2 }

    public class InstallOptions
    {
        public string VersionId;
        public string TargetDir;
        public SourceMode Source = SourceMode.Auto;
        public bool InstallFabric;                 // 兼容旧调用
        public LoaderKind Loader = LoaderKind.Vanilla;
        public string LoaderVersion;               // null / 空 = 自动选最新
        public string FabricApiVersion;            // null = 不装
        public bool VersionIsolation = true;       // PCL 的版本隔离：模组放 versions\<版本>\mods
        public OptiFineInfo OptiFine;              // null = 不装
        public bool OpenOptiFineInstaller = true;  // 下载后是否自动打开安装器
        public IProgress<ProgressInfo> Progress;
        public Action<string> Log;
        public Action<string> Status;
        public CancellationToken Token;
    }

    /// <summary>
    /// 复刻旧版启动器的"下载安装"流水线：版本清单 -> 版本 JSON -> 本体 ->
    /// 依赖库（含 Windows 原生库）-> 资源文件 -> （可选）Fabric。
    /// </summary>
    public class Downloader
    {
        public const string OfficialManifest = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
        public const string MirrorManifest = "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json";
        public const string MirrorBase = "https://bmclapi2.bangbang93.com/";
        public const string AssetBase = "https://resources.download.minecraft.net/";

        private readonly HttpClient http;
        private Action<string> log = delegate { };
        private Action<string> status = delegate { };
        private IProgress<ProgressInfo> progressCb;
        private SourceMode sourceMode = SourceMode.Auto;
        private bool preferMirror;

        private string targetDir = "";
        private string backupRoot;
        private int skippedCount;
        private int replacedCount;

        // 加载器安装后生成的版本文件夹名，例如 fabric-loader-0.16.9-1.21.1
        private string installedLoaderId;

        private string phase = "";
        private int doneCount;
        private int totalCount;

        public Downloader(Action<string> logCallback)
        {
            if (logCallback != null) log = logCallback;
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            ServicePointManager.DefaultConnectionLimit = 64;

            HttpClientHandler handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            http = new HttpClient(handler);
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("MinecraftDownloader/1.0");
        }

        // ------------------------------------------------------------------
        // 公共入口
        // ------------------------------------------------------------------

        public async Task InstallAsync(InstallOptions o)
        {
            if (o.Log != null) log = o.Log;
            if (o.Status != null) status = o.Status;
            progressCb = o.Progress;
            sourceMode = o.Source;
            preferMirror = (o.Source == SourceMode.Mirror);
            CancellationToken ct = o.Token;

            string targetDir = o.TargetDir;
            this.targetDir = targetDir;
            backupRoot = null;
            skippedCount = 0;
            replacedCount = 0;
            installedLoaderId = null;

            LoaderKind loaderKind = o.Loader;
            if (o.InstallFabric) loaderKind = LoaderKind.Fabric;   // 兼容旧调用

            // PCL 的「版本隔离」允许把 26.2 改名成「26.2 投影工坊服务器」这类名字。
            // 这时 versions\26.2 已经不存在，加载器如果还写 inheritsFrom=26.2，
            // PCL 就会报「该版本不可使用 Mod」。所以先找一下能当父版本用的版本。
            string parentMainClass;
            string parentFabricVersion;
            string parentId = FindReusableParentVersion(o.VersionId, targetDir,
                out parentMainClass, out parentFabricVersion);
            bool parentIsCustom = parentId != null
                && !string.Equals(parentId, o.VersionId, StringComparison.OrdinalIgnoreCase);
            bool parentHasFabric = IsFabricMainClass(parentMainClass);

            // 父版本里的 Fabric 和用户指定的 loader 版本不一致时，不要复用，
            // 重新装一份干净的（否则用户选的版本号会被悄悄忽略）。
            bool fabricVersionMismatch = parentHasFabric
                && !string.IsNullOrEmpty(o.LoaderVersion)
                && !string.IsNullOrEmpty(parentFabricVersion)
                && !string.Equals(parentFabricVersion, o.LoaderVersion, StringComparison.OrdinalIgnoreCase);

            // Fabric：已有同名版本时直接复用它当父版本，不再新建 versions\26.2
            bool reuseCustomParent = parentIsCustom && loaderKind == LoaderKind.Fabric
                && !fabricVersionMismatch;
            bool fabricAlreadyInstalled = parentHasFabric && loaderKind == LoaderKind.Fabric
                && !fabricVersionMismatch;

            if (parentIsCustom)
            {
                if (reuseCustomParent)
                    log("检测到已有版本「" + parentId + "」，Fabric 会直接以它作为父版本，不再新建 " + o.VersionId);
                else if (fabricVersionMismatch)
                    log("已有版本「" + parentId + "」带的是 Fabric " + parentFabricVersion
                        + "，与选择的 " + o.LoaderVersion + " 不同，本次新建独立版本");
                else
                    log("检测到已有版本「" + parentId + "」，但它是加载器版本，本次仍新建独立版本");
            }

            string versionDir = Path.Combine(targetDir, "versions", o.VersionId);
            string libRoot = Path.Combine(targetDir, "libraries");
            string assetRoot = Path.Combine(targetDir, "assets");

            if (!reuseCustomParent) Directory.CreateDirectory(versionDir);
            Directory.CreateDirectory(libRoot);
            Directory.CreateDirectory(Path.Combine(assetRoot, "indexes"));
            Directory.CreateDirectory(Path.Combine(assetRoot, "objects"));
            Directory.CreateDirectory(Path.Combine(assetRoot, "log_configs"));

            SetPhase("获取版本清单");
            VersionManifest manifest = await GetManifestAsync(o.Source, ct).ConfigureAwait(false);
            VersionEntry entry = manifest.versions.FirstOrDefault(v => v.id == o.VersionId);
            if (entry == null) throw new Exception("版本清单里找不到版本 " + o.VersionId);

            SetPhase("获取版本信息");
            VersionBundle bundle = await GetVersionJsonAsync(entry, ct).ConfigureAwait(false);
            VersionJson vj = bundle.Json;
            string versionJsonPath = Path.Combine(versionDir, o.VersionId + ".json");

            if (reuseCustomParent)
            {
                log("原版文件用已有的「" + parentId + "」，不重复下载");
            }
            else if (ContentEquals(versionJsonPath, bundle.Raw))
            {
                Interlocked.Increment(ref skippedCount);
                log("版本信息已存在且一致，跳过: " + versionJsonPath);
            }
            else
            {
                if (File.Exists(versionJsonPath))
                {
                    Interlocked.Increment(ref replacedCount);
                    BackupExisting(versionJsonPath);
                }
                File.WriteAllText(versionJsonPath, bundle.Raw, new UTF8Encoding(false));
                log("版本信息已保存: " + versionJsonPath);
            }

            if (vj.javaVersion != null && !string.IsNullOrEmpty(vj.javaVersion.component))
            {
                string comp = vj.javaVersion.component;
                bool present = RuntimeComponentExists(targetDir, comp);
                log(string.Format("游戏需要 Java: {0} (major {1}) — {2}", comp, vj.javaVersion.majorVersion,
                    present ? "本地已安装" : "本地未安装，启动器会自行处理"));
            }

            if (!reuseCustomParent && vj.downloads != null && vj.downloads.client != null)
            {
                SetPhase("下载游戏本体");
                string jarPath = Path.Combine(versionDir, o.VersionId + ".jar");
                string clientMirror = MirrorBase + "version/" + o.VersionId + "/client";
                await DownloadFileAsync(vj.downloads.client.url, clientMirror, jarPath,
                    vj.downloads.client.sha1, vj.downloads.client.size, ct).ConfigureAwait(false);
            }

            if (vj.logging != null && vj.logging.client != null && vj.logging.client.file != null)
            {
                LoggingFileInfo lf = vj.logging.client.file;
                SetPhase("下载日志配置");
                await DownloadFileAsync(lf.url, null, Path.Combine(assetRoot, "log_configs", lf.id),
                    lf.sha1, lf.size, ct).ConfigureAwait(false);
            }

            SetPhase("解析依赖库");
            List<LibraryFile> libs = ResolveLibraries(vj);
            log(string.Format("依赖库 {0} 个（Windows 原生库 {1} 个）", libs.Count, libs.Count(x => x.Extract)));

            BeginPhase("下载依赖库", libs.Count);
            string nativesDir = Path.Combine(versionDir, "natives");
            await ForEachParallel(libs, 8, async delegate (LibraryFile lib)
            {
                string dest = Path.Combine(libRoot, lib.Path.Replace('/', Path.DirectorySeparatorChar));
                await DownloadFileAsync(lib.Url, Mirrorize(lib.Url), dest, lib.Sha1, lib.Size, ct).ConfigureAwait(false);
                if (lib.Extract && !reuseCustomParent)
                {
                    try { ExtractNatives(dest, nativesDir); }
                    catch (Exception ex) { log("  原生库解压失败 " + lib.Name + ": " + ex.Message); }
                }
                ItemDone();
            }, ct).ConfigureAwait(false);

            if (vj.assetIndex != null)
            {
                SetPhase("下载资源索引");
                string indexDest = Path.Combine(assetRoot, "indexes", vj.assetIndex.id + ".json");
                await DownloadFileAsync(vj.assetIndex.url, null, indexDest,
                    vj.assetIndex.sha1, vj.assetIndex.size, ct).ConfigureAwait(false);

                AssetIndexFile index = ParseJson<AssetIndexFile>(File.ReadAllText(indexDest, Encoding.UTF8));
                Dictionary<string, AssetObjectInfo> unique = new Dictionary<string, AssetObjectInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, AssetObjectInfo> kv in index.objects)
                {
                    if (kv.Value == null || string.IsNullOrEmpty(kv.Value.hash)) continue;
                    if (!unique.ContainsKey(kv.Value.hash)) unique[kv.Value.hash] = kv.Value;
                }

                long bytes = 0;
                foreach (AssetObjectInfo a in unique.Values) bytes += a.size;
                log(string.Format("资源文件 {0} 个，共 {1:N1} MB", unique.Count, bytes / 1048576.0));

                BeginPhase("下载资源文件", unique.Count);
                List<AssetObjectInfo> list = unique.Values.ToList();
                await ForEachParallel(list, 16, async delegate (AssetObjectInfo obj)
                {
                    string rel = obj.hash.Substring(0, 2) + "/" + obj.hash;
                    string dest = Path.Combine(assetRoot, "objects", rel.Replace('/', Path.DirectorySeparatorChar));
                    await DownloadFileAsync(AssetBase + rel, MirrorBase + "assets/" + rel, dest,
                        obj.hash, obj.size, ct).ConfigureAwait(false);
                    ItemDone();
                }, ct).ConfigureAwait(false);
            }

            if (loaderKind == LoaderKind.Fabric)
            {
                if (fabricAlreadyInstalled)
                {
                    installedLoaderId = parentId;
                    log("「" + parentId + "」里已经有 Fabric 了，直接复用它，不再重复安装");
                }
                else
                {
                    await InstallFabricAsync(o.VersionId, targetDir, ct, o.LoaderVersion,
                        reuseCustomParent ? parentId : null).ConfigureAwait(false);
                }

                // PCL 的「版本隔离」把 mods 放在 versions\<版本>\mods 里；
                // 不隔离时才放 .minecraft\mods。
                string modsDir = string.IsNullOrEmpty(installedLoaderId)
                    ? Path.Combine(targetDir, "mods")
                    : Path.Combine(targetDir, "versions", installedLoaderId, "mods");

                if (o.VersionIsolation && !string.IsNullOrEmpty(installedLoaderId))
                    Directory.CreateDirectory(modsDir);

                if (!string.IsNullOrEmpty(o.FabricApiVersion))
                {
                    await InstallFabricApiAsync(o.VersionId, modsDir, o.FabricApiVersion, ct).ConfigureAwait(false);
                }
            }
            else if (loaderKind == LoaderKind.Forge || loaderKind == LoaderKind.NeoForge)
            {
                await InstallModLoaderAsync(loaderKind, o.VersionId, o.LoaderVersion, vj, targetDir, ct)
                    .ConfigureAwait(false);

                if (o.VersionIsolation && !string.IsNullOrEmpty(installedLoaderId))
                {
                    string vmods = Path.Combine(targetDir, "versions", installedLoaderId, "mods");
                    Directory.CreateDirectory(vmods);
                    log("版本隔离：模组目录已就绪 " + vmods);
                }
            }

            if (o.OptiFine != null)
            {
                string optifineJar = await DownloadOptiFineAsync(o.VersionId, o.OptiFine, ct).ConfigureAwait(false);
                log("OptiFine 安装器已就绪: " + optifineJar);

                if (o.OpenOptiFineInstaller)
                {
                    int need = vj.javaVersion != null ? vj.javaVersion.majorVersion : 8;
                    string java = FindJavaExe(targetDir, need);
                    if (java == null)
                    {
                        log("没有找到合适的 Java，请手动双击上面的安装器并点 Install");
                    }
                    else
                    {
                        LaunchOptiFineInstaller(java, optifineJar);
                        log("已打开 OptiFine 安装器：点 Install 即可；装完 PCL 里会多一个 OptiFine 版本");
                    }
                }
            }

            SetPhase("完成");
            log("全部完成: " + targetDir);
            log(string.Format("本次跳过 {0} 个已存在且校验一致的文件，替换 {1} 个校验不符的文件",
                skippedCount, replacedCount));
            if (backupRoot != null)
            {
                log("被替换的原文件已备份到: " + backupRoot);
            }
        }

        // ------------------------------------------------------------------
        // 清单 / 版本信息
        // ------------------------------------------------------------------

        public async Task<VersionManifest> GetManifestAsync(SourceMode mode, CancellationToken ct)
        {
            Exception last = null;

            if (mode != SourceMode.Mirror)
            {
                try
                {
                    return await ParseJsonAsync<VersionManifest>(OfficialManifest, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    last = ex;
                    log("官方源获取版本清单失败: " + ex.Message);
                    if (mode == SourceMode.Official) throw;
                }
            }

            if (mode != SourceMode.Official)
            {
                try
                {
                    log("改用 BMCLAPI 镜像获取版本清单…");
                    return await ParseJsonAsync<VersionManifest>(MirrorManifest, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    last = ex;
                    log("镜像源获取版本清单失败: " + ex.Message);
                }
            }

            throw new Exception("无法获取版本清单" + (last != null ? ": " + last.Message : ""));
        }

        public async Task<VersionBundle> GetVersionJsonAsync(VersionEntry entry, CancellationToken ct)
        {
            string mirrorUrl = MirrorBase + "version/" + entry.id + "/json";
            string primary = preferMirror ? mirrorUrl : entry.url;

            try
            {
                string raw = await GetTextAsync(primary, ct).ConfigureAwait(false);
                return new VersionBundle { Raw = raw, Json = ParseJson<VersionJson>(raw) };
            }
            catch (Exception ex)
            {
                if (preferMirror || sourceMode == SourceMode.Official) throw;
                log("官方版本信息获取失败，改用镜像: " + ex.Message);
            }

            // C# 5 不允许在 catch 块里 await，所以镜像请求放在 catch 之后。
            string mirrored = await GetTextAsync(mirrorUrl, ct).ConfigureAwait(false);
            return new VersionBundle { Raw = mirrored, Json = ParseJson<VersionJson>(mirrored) };
        }

        // ------------------------------------------------------------------
        // 依赖库
        // ------------------------------------------------------------------

        public static List<LibraryFile> ResolveLibraries(VersionJson vj)
        {
            List<LibraryFile> result = new List<LibraryFile>();
            if (vj == null || vj.libraries == null) return result;

            foreach (LibraryInfo lib in vj.libraries)
            {
                if (!IsAllowed(lib.rules)) continue;

                bool isNative = lib.name != null
                    && lib.name.IndexOf(":natives-windows", StringComparison.OrdinalIgnoreCase) >= 0
                    && lib.name.IndexOf("arm", StringComparison.OrdinalIgnoreCase) < 0;

                if (lib.downloads != null && lib.downloads.artifact != null
                    && !string.IsNullOrEmpty(lib.downloads.artifact.url))
                {
                    DownloadInfo a = lib.downloads.artifact;
                    result.Add(new LibraryFile
                    {
                        Name = lib.name,
                        Path = a.path,
                        Url = a.url,
                        Sha1 = a.sha1,
                        Size = a.size,
                        Extract = isNative
                    });
                }
                else if (lib.downloads != null && lib.downloads.classifiers != null)
                {
                    foreach (KeyValuePair<string, DownloadInfo> kv in lib.downloads.classifiers)
                    {
                        if (!kv.Key.StartsWith("natives-windows", StringComparison.OrdinalIgnoreCase)) continue;
                        if (kv.Key.IndexOf("arm", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        DownloadInfo a = kv.Value;
                        if (a == null || string.IsNullOrEmpty(a.url)) continue;
                        result.Add(new LibraryFile
                        {
                            Name = lib.name,
                            Path = a.path,
                            Url = a.url,
                            Sha1 = a.sha1,
                            Size = a.size,
                            Extract = true
                        });
                    }
                }
                else if (!string.IsNullOrEmpty(lib.url) && !string.IsNullOrEmpty(lib.name))
                {
                    // Fabric profile：只有 maven 坐标和仓库根地址
                    string path = MavenToPath(lib.name);
                    if (path == null) continue;
                    result.Add(new LibraryFile
                    {
                        Name = lib.name,
                        Path = path,
                        Url = lib.url.TrimEnd('/') + "/" + path,
                        Sha1 = null,
                        Size = -1,
                        Extract = false
                    });
                }
            }

            // 同一路径可能重复出现（例如 b1.7.3 的 jinput-platform 就列了两次），
            // 去重后再返回，避免同一文件被并发下载、并发解压。
            Dictionary<string, LibraryFile> unique = new Dictionary<string, LibraryFile>(StringComparer.OrdinalIgnoreCase);
            foreach (LibraryFile f in result)
            {
                LibraryFile existing;
                if (unique.TryGetValue(f.Path, out existing))
                {
                    existing.Extract |= f.Extract;
                }
                else
                {
                    unique[f.Path] = f;
                }
            }

            return new List<LibraryFile>(unique.Values);
        }

        public static bool IsAllowed(List<RuleInfo> rules)
        {
            if (rules == null || rules.Count == 0) return true;

            bool allow = false;
            foreach (RuleInfo rule in rules)
            {
                bool match = true;

                if (rule.os != null)
                {
                    string name;
                    if (rule.os.TryGetValue("name", out name)
                        && !string.Equals(name, "windows", StringComparison.OrdinalIgnoreCase))
                    {
                        match = false;
                    }

                    string arch;
                    if (match && rule.os.TryGetValue("arch", out arch))
                    {
                        if (!(string.Equals(arch, "x86_64", StringComparison.OrdinalIgnoreCase)
                              || string.Equals(arch, "amd64", StringComparison.OrdinalIgnoreCase)))
                        {
                            match = false;
                        }
                    }
                }

                if (match && rule.features != null)
                {
                    foreach (KeyValuePair<string, bool> f in rule.features)
                    {
                        // 我们不提供任何可选特性（demo、自定义分辨率等）
                        if (f.Value) match = false;
                    }
                }

                if (match) allow = string.Equals(rule.action, "allow", StringComparison.OrdinalIgnoreCase);
            }

            return allow;
        }

        public static string MavenToPath(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            string ext = "jar";
            int at = name.IndexOf('@');
            if (at >= 0)
            {
                ext = name.Substring(at + 1);
                name = name.Substring(0, at);
            }

            string[] p = name.Split(':');
            if (p.Length < 3) return null;

            string group = p[0].Replace('.', '/');
            string artifact = p[1];
            string version = p[2];
            string classifier = p.Length > 3 && p[3].Length > 0 ? "-" + p[3] : "";

            return group + "/" + artifact + "/" + version + "/" + artifact + "-" + version + classifier + "." + ext;
        }

        // ------------------------------------------------------------------
        // 父版本解析（PCL 版本隔离 / 版本改名）
        // ------------------------------------------------------------------

        /// <summary>
        /// 找能当作加载器父版本的已有版本：
        ///   1) versions\&lt;游戏版本&gt;\&lt;游戏版本&gt;.json 存在，直接用；
        ///   2) 否则找 PCL 改过名的版本，例如「26.2 投影工坊服务器」。
        /// 只认自包含（没有 inheritsFrom）而且同名 jar 也在的版本。
        /// </summary>
        private static string FindReusableParentVersion(string gameVersion, string targetDir,
            out string mainClass, out string fabricVersion)
        {
            mainClass = null;
            fabricVersion = null;

            string versions = Path.Combine(targetDir, "versions");
            if (!Directory.Exists(versions)) return null;

            string exactDir = Path.Combine(versions, gameVersion);
            string exactJson = Path.Combine(exactDir, gameVersion + ".json");
            if (File.Exists(exactJson) && File.Exists(Path.Combine(exactDir, gameVersion + ".jar")))
            {
                VersionJson exact = ReadVersionJson(exactJson);
                if (exact != null && !string.IsNullOrEmpty(exact.mainClass))
                {
                    mainClass = exact.mainClass;
                    fabricVersion = FindFabricLoaderVersion(exact);
                    return gameVersion;
                }
            }

            string bestPlain = null, bestPlainClass = null;
            string bestAny = null, bestAnyClass = null, bestAnyFabric = null;
            DateTime plainTime = DateTime.MinValue;
            DateTime anyTime = DateTime.MinValue;

            foreach (string dir in Directory.GetDirectories(versions))
            {
                string name = Path.GetFileName(dir);
                if (!name.StartsWith(gameVersion, StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Length > gameVersion.Length)
                {
                    char sep = name[gameVersion.Length];
                    if (sep != ' ' && sep != '-' && sep != '_') continue;
                }

                string json = Path.Combine(dir, name + ".json");
                if (!File.Exists(json)) continue;
                if (!File.Exists(Path.Combine(dir, name + ".jar"))) continue;

                VersionJson vj;
                try { vj = ParseJson<VersionJson>(File.ReadAllText(json, Encoding.UTF8)); }
                catch { continue; }

                if (vj == null || !string.IsNullOrEmpty(vj.inheritsFrom)) continue;
                if (string.IsNullOrEmpty(vj.mainClass)) continue;

                DateTime t = File.GetLastWriteTime(json);
                if (!IsModdedMainClass(vj.mainClass))
                {
                    if (t > plainTime) { plainTime = t; bestPlain = name; bestPlainClass = vj.mainClass; }
                }
                if (t > anyTime)
                {
                    anyTime = t;
                    bestAny = name;
                    bestAnyClass = vj.mainClass;
                    bestAnyFabric = FindFabricLoaderVersion(vj);
                }
            }

            if (bestPlain != null)
            {
                mainClass = bestPlainClass;
                return bestPlain;
            }

            if (bestAny != null)
            {
                mainClass = bestAnyClass;
                fabricVersion = bestAnyFabric;
                return bestAny;
            }

            return null;
        }

        private static VersionJson ReadVersionJson(string jsonPath)
        {
            try
            {
                return ParseJson<VersionJson>(File.ReadAllText(jsonPath, Encoding.UTF8));
            }
            catch { return null; }
        }

        /// <summary>从版本 JSON 的库里找出 fabric-loader 的版本号，例如 0.20.1。</summary>
        private static string FindFabricLoaderVersion(VersionJson vj)
        {
            if (vj == null || vj.libraries == null) return null;

            const string prefix = "net.fabricmc:fabric-loader:";
            foreach (LibraryInfo lib in vj.libraries)
            {
                if (lib == null || string.IsNullOrEmpty(lib.name)) continue;
                if (!lib.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                string rest = lib.name.Substring(prefix.Length);
                int colon = rest.IndexOf(':');
                return colon > 0 ? rest.Substring(0, colon) : rest;
            }

            return null;
        }

        private static bool IsModdedMainClass(string mainClass)
        {
            if (string.IsNullOrEmpty(mainClass)) return false;
            string c = mainClass.ToLowerInvariant();
            return c.IndexOf("knot", StringComparison.Ordinal) >= 0
                || c.IndexOf("fabric", StringComparison.Ordinal) >= 0
                || c.IndexOf("forge", StringComparison.Ordinal) >= 0
                || c.IndexOf("bootstrap", StringComparison.Ordinal) >= 0
                || c.IndexOf("launchwrapper", StringComparison.Ordinal) >= 0
                || c.IndexOf("quilt", StringComparison.Ordinal) >= 0;
        }

        private static bool IsFabricMainClass(string mainClass)
        {
            if (string.IsNullOrEmpty(mainClass)) return false;
            string c = mainClass.ToLowerInvariant();
            return c.IndexOf("knot", StringComparison.Ordinal) >= 0
                || c.IndexOf("fabric", StringComparison.Ordinal) >= 0;
        }

        /// <summary>把 Fabric profile 里的 inheritsFrom 改成还存在的父版本名。</summary>
        private static string ReplaceInheritsFrom(string json, string parentId)
        {
            int key = json.IndexOf("\"inheritsFrom\"", StringComparison.Ordinal);
            if (key < 0) return json;

            int colon = json.IndexOf(':', key);
            if (colon < 0) return json;

            int first = json.IndexOf('"', colon);
            if (first < 0) return json;

            int second = json.IndexOf('"', first + 1);
            if (second < 0) return json;

            string escaped = parentId.Replace("\\", "\\\\").Replace("\"", "\\\"");
            return json.Substring(0, first + 1) + escaped + json.Substring(second);
        }

        /// <summary>替换 JSON 里第一个同名字符串字段，例如改 id。</summary>
        private static string ReplaceJsonStringField(string json, string field, string value)
        {
            string key = "\"" + field + "\"";
            int k = json.IndexOf(key, StringComparison.Ordinal);
            if (k < 0) return json;

            int colon = json.IndexOf(':', k + key.Length);
            if (colon < 0) return json;

            int first = json.IndexOf('"', colon);
            if (first < 0) return json;

            int second = json.IndexOf('"', first + 1);
            if (second < 0) return json;

            string escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
            return json.Substring(0, first + 1) + escaped + json.Substring(second);
        }

        /// <summary>
        /// PCL 的版本文件夹命名：1.21.10-Fabric 0.18.1 / 1.20.1-Forge_47.4.10 /
        /// 1.21.1-NeoForge_21.1.265
        /// </summary>
        private static string PclVersionName(LoaderKind kind, string gameVersion, string loaderVersion)
        {
            string loader = kind == LoaderKind.NeoForge ? "NeoForge"
                : (kind == LoaderKind.Forge ? "Forge" : "Fabric");
            string sep = kind == LoaderKind.Fabric ? " " : "_";
            return gameVersion + "-" + loader + sep + loaderVersion;
        }

        /// <summary>
        /// 把安装器生成的版本目录改成 PCL 的命名，并同步 json 里的 id 和文件名。
        /// 目标目录已存在时不动，返回 false。
        /// </summary>
        private static bool RenameVersionDir(string versionsRoot, string oldName, string newName)
        {
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return true;

            string oldDir = Path.Combine(versionsRoot, oldName);
            string newDir = Path.Combine(versionsRoot, newName);
            if (!Directory.Exists(oldDir) || Directory.Exists(newDir)) return false;

            try { Directory.Move(oldDir, newDir); }
            catch { return false; }

            // <旧名>.json / <旧名>.jar 也改成新名字
            try
            {
                foreach (string file in Directory.GetFiles(newDir))
                {
                    string fileName = Path.GetFileName(file);
                    if (!fileName.StartsWith(oldName, StringComparison.OrdinalIgnoreCase)) continue;

                    string renamed = newName + fileName.Substring(oldName.Length);
                    try { File.Move(file, Path.Combine(newDir, renamed)); }
                    catch { }
                }

                foreach (string sub in Directory.GetDirectories(newDir))
                {
                    string subName = Path.GetFileName(sub);
                    if (!subName.StartsWith(oldName, StringComparison.OrdinalIgnoreCase)) continue;

                    string renamed = newName + subName.Substring(oldName.Length);
                    try { Directory.Move(sub, Path.Combine(newDir, renamed)); }
                    catch { }
                }
            }
            catch { }

            string json = Path.Combine(newDir, newName + ".json");
            if (File.Exists(json))
            {
                try
                {
                    string text = File.ReadAllText(json, Encoding.UTF8);
                    File.WriteAllText(json, ReplaceJsonStringField(text, "id", newName),
                        new UTF8Encoding(false));
                }
                catch { }
            }

            return true;
        }

        // ------------------------------------------------------------------
        // Fabric
        // ------------------------------------------------------------------

        private async Task InstallFabricAsync(string gameVersion, string targetDir, CancellationToken ct,
            string requestedLoader, string parentVersionId)
        {
            SetPhase("查询 Fabric 版本");
            string listUrl = "https://meta.fabricmc.net/v2/versions/loader/" + Uri.EscapeDataString(gameVersion);
            List<FabricLoaderEntry> loads = ParseJson<List<FabricLoaderEntry>>(
                await GetTextWithRetryAsync(listUrl, 3, ct).ConfigureAwait(false));

            if (loads == null || loads.Count == 0)
                throw new Exception("Fabric 没有适用于 " + gameVersion + " 的版本");

            FabricLoaderEntry pick = null;
            if (!string.IsNullOrEmpty(requestedLoader))
            {
                pick = loads.FirstOrDefault(x => x.loader != null && x.loader.version == requestedLoader);
                if (pick == null)
                    throw new Exception("Fabric 没有 loader 版本 " + requestedLoader);
            }
            else
            {
                pick = loads.FirstOrDefault(x => x.loader != null && x.loader.stable);
            }
            if (pick == null) pick = loads[0];
            string loaderVersion = pick.loader.version;
            log("Fabric loader " + loaderVersion);

            // 和 PCL 一样用「1.21.10-Fabric 0.18.1」这种文件夹名
            string versionId = PclVersionName(LoaderKind.Fabric, gameVersion, loaderVersion);

            string profileUrl = "https://meta.fabricmc.net/v2/versions/loader/"
                + gameVersion + "/" + loaderVersion + "/profile/json";
            string raw = await GetTextWithRetryAsync(profileUrl, 3, ct).ConfigureAwait(false);

            // Fabric 官方 profile 写的是 inheritsFrom=原版版本号。
            // 如果原版文件夹已经被 PCL 改名（例如「26.2 投影工坊服务器」），
            // 就把父版本改成那个还存在的文件夹，否则 PCL 找不到父版本。
            if (!string.IsNullOrEmpty(parentVersionId)
                && !string.Equals(parentVersionId, gameVersion, StringComparison.OrdinalIgnoreCase))
            {
                raw = ReplaceInheritsFrom(raw, parentVersionId);
                log("Fabric 父版本: " + parentVersionId);
            }

            // Fabric 官方 profile 的 id 是 fabric-loader-...，这里换成 PCL 的命名
            raw = ReplaceJsonStringField(raw, "id", versionId);

            VersionJson profile = ParseJson<VersionJson>(raw);

            string dir = Path.Combine(targetDir, "versions", versionId);
            Directory.CreateDirectory(dir);

            string profileJson = Path.Combine(dir, versionId + ".json");
            string mergedJar = Path.Combine(dir, versionId + ".jar");

            // 这个文件夹已经有完整 jar（PCL 合并过的版本），不要覆盖它的 json，
            // 只把缺的库补上。
            if (File.Exists(profileJson) && File.Exists(mergedJar))
            {
                Interlocked.Increment(ref skippedCount);
                log("已存在版本: " + versionId + "，直接复用，不改它的 json");
            }
            else if (ContentEquals(profileJson, raw))
            {
                Interlocked.Increment(ref skippedCount);
            }
            else
            {
                if (File.Exists(profileJson))
                {
                    Interlocked.Increment(ref replacedCount);
                    BackupExisting(profileJson);
                }
                File.WriteAllText(profileJson, raw, new UTF8Encoding(false));
            }

            List<LibraryFile> libs = ResolveLibraries(profile);
            BeginPhase("下载 Fabric 组件", libs.Count);
            string libRoot = Path.Combine(targetDir, "libraries");

            await ForEachParallel(libs, 8, async delegate (LibraryFile lib)
            {
                string dest = Path.Combine(libRoot, lib.Path.Replace('/', Path.DirectorySeparatorChar));
                await DownloadFileAsync(lib.Url, Mirrorize(lib.Url), dest, lib.Sha1, lib.Size, ct).ConfigureAwait(false);
                ItemDone();
            }, ct).ConfigureAwait(false);

            log("Fabric 安装完成: " + versionId);
            installedLoaderId = versionId;
        }

        // ------------------------------------------------------------------
        // 加载器版本列表
        // ------------------------------------------------------------------

        public async Task<List<LoaderVersionInfo>> GetLoaderVersionsAsync(
            LoaderKind kind, string gameVersion, CancellationToken ct)
        {
            if (kind == LoaderKind.Fabric)
                return await GetFabricVersionsAsync(gameVersion, ct).ConfigureAwait(false);
            if (kind == LoaderKind.Forge)
                return await GetForgeVersionsAsync(gameVersion, ct).ConfigureAwait(false);
            if (kind == LoaderKind.NeoForge)
                return await GetNeoForgeVersionsAsync(gameVersion, ct).ConfigureAwait(false);

            return new List<LoaderVersionInfo>();
        }

        private async Task<List<LoaderVersionInfo>> GetFabricVersionsAsync(string gameVersion, CancellationToken ct)
        {
            string url = "https://meta.fabricmc.net/v2/versions/loader/" + Uri.EscapeDataString(gameVersion);
            List<FabricLoaderEntry> entries = ParseJson<List<FabricLoaderEntry>>(
                await GetTextWithRetryAsync(url, 3, ct).ConfigureAwait(false));

            List<LoaderVersionInfo> stable = new List<LoaderVersionInfo>();
            List<LoaderVersionInfo> unstable = new List<LoaderVersionInfo>();

            if (entries != null)
            {
                foreach (FabricLoaderEntry e in entries)
                {
                    if (e == null || e.loader == null || string.IsNullOrEmpty(e.loader.version)) continue;

                    LoaderVersionInfo v = new LoaderVersionInfo();
                    v.Id = e.loader.version;
                    v.Label = e.loader.version;

                    if (e.loader.stable)
                    {
                        v.Label += "（稳定）";
                        stable.Add(v);
                    }
                    else
                    {
                        unstable.Add(v);
                    }
                }
            }

            stable.AddRange(unstable);
            return stable;
        }

        private async Task<List<LoaderVersionInfo>> GetForgeVersionsAsync(string gameVersion, CancellationToken ct)
        {
            List<string> builds = new List<string>();
            Exception last = null;

            // 国内直连 Forge 的 maven 经常超时，自动模式先用 BMCLAPI 的列表。
            if (sourceMode != SourceMode.Official)
            {
                try
                {
                    string url = "https://bmclapi2.bangbang93.com/forge/minecraft/" + Uri.EscapeDataString(gameVersion);
                    List<ForgeBuildInfo> list = ParseJson<List<ForgeBuildInfo>>(
                        await GetTextAsync(url, ct).ConfigureAwait(false));

                    if (list != null)
                    {
                        foreach (ForgeBuildInfo b in list)
                        {
                            if (b != null && !string.IsNullOrEmpty(b.version)) builds.Add(b.version);
                        }
                    }
                }
                catch (Exception ex)
                {
                    last = ex;
                    log("镜像 Forge 版本列表获取失败: " + ex.Message);
                }
            }

            if (builds.Count == 0 && sourceMode != SourceMode.Mirror)
            {
                try
                {
                    string url = "https://files.minecraftforge.net/net/minecraftforge/forge/maven-metadata.json";
                    Dictionary<string, List<string>> all = ParseJson<Dictionary<string, List<string>>>(
                        await GetTextAsync(url, ct).ConfigureAwait(false));

                    List<string> found;
                    if (all != null && all.TryGetValue(gameVersion, out found) && found != null)
                        builds.AddRange(found);
                }
                catch (Exception ex)
                {
                    last = ex;
                    log("官方 Forge 版本列表获取失败: " + ex.Message);
                }
            }

            List<string> unique = new List<string>();
            foreach (string b in builds)
            {
                if (string.IsNullOrEmpty(b)) continue;
                if (unique.Any(x => string.Equals(x, b, StringComparison.OrdinalIgnoreCase))) continue;
                unique.Add(b);
            }

            unique.Sort(CompareVersions);
            unique.Reverse();

            List<LoaderVersionInfo> result = new List<LoaderVersionInfo>();
            for (int i = 0; i < unique.Count; i++)
            {
                LoaderVersionInfo v = new LoaderVersionInfo();
                v.Id = unique[i];
                v.Label = unique[i] + (i == 0 ? "（最新）" : "");
                result.Add(v);
            }

            if (result.Count == 0 && last != null) throw new Exception(last.Message);
            return result;
        }

        private async Task<List<LoaderVersionInfo>> GetNeoForgeVersionsAsync(string gameVersion, CancellationToken ct)
        {
            string xml = null;
            Exception last = null;

            if (sourceMode != SourceMode.Official)
            {
                try
                {
                    xml = await GetTextAsync(
                        "https://bmclapi2.bangbang93.com/maven/net/neoforged/neoforge/maven-metadata.xml",
                        ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    last = ex;
                    log("镜像 NeoForge 版本列表获取失败: " + ex.Message);
                }
            }

            if (xml == null && sourceMode != SourceMode.Mirror)
            {
                try
                {
                    xml = await GetTextAsync(
                        "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml",
                        ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    last = ex;
                    log("官方 NeoForge 版本列表获取失败: " + ex.Message);
                }
            }

            List<LoaderVersionInfo> result = new List<LoaderVersionInfo>();
            if (xml != null)
            {
                // 1.21.1 -> 21.1.，26.3 -> 26.3.
                string prefix = gameVersion.StartsWith("1.", StringComparison.Ordinal)
                    ? gameVersion.Substring(2)
                    : gameVersion;

                List<string> versions = new List<string>();
                foreach (string v in ParseMavenVersions(xml))
                {
                    if (!v.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)) continue;
                    versions.Add(v);
                }

                versions.Sort(CompareVersions);
                versions.Reverse();

                for (int i = 0; i < versions.Count; i++)
                {
                    bool beta = versions[i].IndexOf("-beta", StringComparison.OrdinalIgnoreCase) >= 0;
                    LoaderVersionInfo v = new LoaderVersionInfo();
                    v.Id = versions[i];
                    v.Label = versions[i] + (beta ? "（beta）" : (i == 0 ? "（最新）" : ""));
                    result.Add(v);
                }
            }

            if (result.Count == 0 && last != null) throw new Exception(last.Message);
            return result;
        }

        public async Task<List<OptiFineInfo>> GetOptiFineVersionsAsync(string gameVersion, CancellationToken ct)
        {
            string url = "https://bmclapi2.bangbang93.com/optifine/" + Uri.EscapeDataString(gameVersion);
            List<OptiFineInfo> all = ParseJson<List<OptiFineInfo>>(
                await GetTextAsync(url, ct).ConfigureAwait(false));

            List<OptiFineInfo> result = new List<OptiFineInfo>();
            if (all != null)
            {
                foreach (OptiFineInfo o in all)
                {
                    if (o == null || string.IsNullOrEmpty(o.patch)) continue;
                    if (o.patch.StartsWith("pre", StringComparison.OrdinalIgnoreCase)) continue;
                    if (o.filename != null && o.filename.StartsWith("preview_", StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add(o);
                }
            }
            return result;
        }

        public async Task<List<string>> GetFabricApiVersionsAsync(string gameVersion, CancellationToken ct)
        {
            string xml = null;
            Exception last = null;

            try
            {
                // BMCLAPI 不镜像 fabric-api 的 maven-metadata.xml（返回 404），只能走官方。
                // 本机网络偶尔会超时，重试几次。
                xml = await GetTextWithRetryAsync(
                    "https://maven.fabricmc.net/net/fabricmc/fabric-api/fabric-api/maven-metadata.xml",
                    3, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                last = ex;
                log("Fabric API 列表获取失败: " + ex.Message);
            }

            List<string> result = new List<string>();
            if (xml != null)
            {
                foreach (string v in ParseMavenVersions(xml))
                {
                    if (v.IndexOf("-pre", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (!v.EndsWith("+" + gameVersion, StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add(v);
                }
            }

            result.Sort(CompareVersions);
            result.Reverse();

            if (result.Count == 0 && last != null) throw new Exception(last.Message);
            return result;
        }

        // ------------------------------------------------------------------
        // Forge / NeoForge 安装（调用官方安装器）
        // ------------------------------------------------------------------

        private async Task InstallModLoaderAsync(LoaderKind kind, string gameVersion, string requestedVersion,
            VersionJson vj, string targetDir, CancellationToken ct)
        {
            string name = kind == LoaderKind.NeoForge ? "NeoForge" : "Forge";
            string version = requestedVersion;

            if (string.IsNullOrEmpty(version))
            {
                SetPhase("查询 " + name + " 版本");
                List<LoaderVersionInfo> available = await GetLoaderVersionsAsync(kind, gameVersion, ct).ConfigureAwait(false);
                if (available.Count == 0)
                    throw new Exception(name + " 没有适用于 " + gameVersion + " 的版本");
                version = available[0].Id;
            }

            log(name + " " + version);

            // 和 PCL 一样：1.20.1-Forge_47.4.10 / 1.21.1-NeoForge_21.1.265
            string versionsRoot = Path.Combine(targetDir, "versions");
            string expectedName = PclVersionName(kind, gameVersion, version);
            string expectedDir = Path.Combine(versionsRoot, expectedName);
            if (File.Exists(Path.Combine(expectedDir, expectedName + ".json")))
            {
                installedLoaderId = expectedName;
                log("已存在版本: " + expectedName + "，跳过安装器");
                return;
            }

            string file;
            string official;
            string mirror;

            if (kind == LoaderKind.NeoForge)
            {
                file = "neoforge-" + version + "-installer.jar";
                official = "https://maven.neoforged.net/releases/net/neoforged/neoforge/"
                    + version + "/" + file;
                mirror = MirrorBase + "maven/net/neoforged/neoforge/" + version + "/" + file;
            }
            else
            {
                string dirName = gameVersion + "-" + version;
                file = "forge-" + dirName + "-installer.jar";
                official = "https://maven.minecraftforge.net/net/minecraftforge/forge/"
                    + dirName + "/" + file;
                mirror = MirrorBase + "maven/net/minecraftforge/forge/" + dirName + "/" + file;
            }

            string installerDir = Path.Combine(Path.GetTempPath(), "MinecraftDownloader", "installers");
            Directory.CreateDirectory(installerDir);
            string jarPath = Path.Combine(installerDir, file);

            SetPhase("下载 " + name + " 安装器");
            await DownloadFileAsync(official, mirror, jarPath, null, -1, ct).ConfigureAwait(false);

            int need = (vj != null && vj.javaVersion != null && vj.javaVersion.majorVersion > 0)
                ? vj.javaVersion.majorVersion
                : 8;

            string java = FindJavaExe(targetDir, need);
            if (java == null)
                throw new Exception("运行 " + name + " 安装器需要 Java " + need
                    + "，本机没有找到。请先安装 Java " + need + "，或在 PATH / JAVA_HOME 里配置。");

            log("使用 Java: " + java);

            int usedMajor = ReadJavaMajor(java);
            if (usedMajor > 0 && usedMajor > need)
                log("提示: 本机没有 Java " + need + "，改用 Java " + usedMajor + " 运行安装器。"
                    + "若安装器报错，可先用 PCL 装好 Java " + need + "（PCL 设置 → Java → 自动安装）再重试。");

            List<string> before = ListVersionDirs(targetDir);

            // Forge/NeoForge 安装器会检查 launcher_profiles.json（正版启动器生成的文件）。
            // 只在该文件不存在时补一个最小骨架，已有文件绝不修改。
            EnsureLauncherProfiles(targetDir);

            // 先把安装器要用的库从镜像预下载好：
            //   1) NeoForge 的安装器不认 --mirror，会死磕官方 maven（本机网络必超时）
            //   2) 预下载后安装器只做本地补丁，速度快很多
            await PreSeedInstallerLibrariesAsync(jarPath, targetDir, ct).ConfigureAwait(false);

            SetPhase("运行 " + name + " 安装器（可能需要几分钟）");
            bool ok = await RunInstallerAsync(java, jarPath, targetDir, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            if (!ok) throw new Exception(name + " 安装器执行失败，详细信息见日志");

            List<string> after = ListVersionDirs(targetDir);
            bool added = false;
            foreach (string dir in after)
            {
                if (before.Any(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase))) continue;

                added = true;

                if (string.Equals(dir, expectedName, StringComparison.OrdinalIgnoreCase))
                {
                    installedLoaderId = expectedName;
                    log("已生成版本: " + expectedName);
                }
                else if (RenameVersionDir(versionsRoot, dir, expectedName))
                {
                    installedLoaderId = expectedName;
                    log("已生成版本: " + expectedName);
                }
                else
                {
                    // 目标名已被占用或改名失败，保留安装器的原名，至少还能启动
                    installedLoaderId = dir;
                    log("已生成版本: " + dir + "（改名失败，保留原名）");
                }
            }

            if (!added)
            {
                if (File.Exists(Path.Combine(expectedDir, expectedName + ".json")))
                {
                    installedLoaderId = expectedName;
                    log("已存在版本: " + expectedName);
                }
                else
                {
                    installedLoaderId = after.FirstOrDefault(x =>
                        x.StartsWith(gameVersion + "-" + version, StringComparison.OrdinalIgnoreCase)
                        || x.StartsWith(version, StringComparison.OrdinalIgnoreCase));
                    if (installedLoaderId == null)
                        log("没有检测到新的版本目录（可能之前已经装过这个 " + name + " 版本）");
                }
            }
        }

        /// <summary>
        /// 从 installer.jar 里的 version.json / install_profile.json 读取库清单，
        /// 先把缺的库从镜像下好，安装器就只需要做本地补丁。
        /// </summary>
        private async Task PreSeedInstallerLibrariesAsync(string jarPath, string targetDir,
            CancellationToken ct)
        {
            List<InstallerLibraryFile> found = new List<InstallerLibraryFile>();

            try
            {
                using (ZipArchive zip = ZipFile.OpenRead(jarPath))
                {
                    string[] names = new string[] { "version.json", "install_profile.json" };
                    foreach (string entryName in names)
                    {
                        ZipArchiveEntry entry = zip.GetEntry(entryName);
                        if (entry == null) continue;

                        string json;
                        using (StreamReader reader = new StreamReader(entry.Open(), Encoding.UTF8))
                            json = reader.ReadToEnd();

                        InstallerVersionFile vf = ParseJson<InstallerVersionFile>(json);
                        if (vf != null && vf.libraries != null) found.AddRange(vf.libraries);
                    }
                }
            }
            catch (Exception ex)
            {
                log("  读取安装器依赖清单失败: " + ex.Message);
                return;
            }

            Dictionary<string, InstallerLibraryFile> unique =
                new Dictionary<string, InstallerLibraryFile>(StringComparer.OrdinalIgnoreCase);

            foreach (InstallerLibraryFile lf in found)
            {
                if (lf == null || string.IsNullOrEmpty(lf.name)) continue;
                if (!unique.ContainsKey(lf.name)) unique[lf.name] = lf;
            }

            string libRoot = Path.Combine(targetDir, "libraries");
            List<InstallerLibraryFile> todo = new List<InstallerLibraryFile>();

            foreach (InstallerLibraryFile lf in unique.Values)
            {
                string rel = RelativePathOf(lf);
                if (string.IsNullOrEmpty(rel)) continue;

                string dest = Path.Combine(libRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                string sha1 = ArtifactOf(lf) != null ? ArtifactOf(lf).sha1 : null;
                if (IsComplete(dest, sha1, -1)) continue;

                todo.Add(lf);
            }

            if (todo.Count == 0) return;

            log("安装器依赖 " + unique.Count + " 个，需要下载 " + todo.Count + " 个（走镜像）");
            BeginPhase("准备安装器依赖", todo.Count);

            await ForEachParallel(todo, 8, async delegate (InstallerLibraryFile lf)
            {
                string rel = RelativePathOf(lf);
                InstallerArtifact art = ArtifactOf(lf);
                string sha1 = art != null ? art.sha1 : null;
                string official = art != null ? art.url : null;
                string dest = Path.Combine(libRoot, rel.Replace('/', Path.DirectorySeparatorChar));

                try
                {
                    if (sourceMode == SourceMode.Official || string.IsNullOrEmpty(official))
                        await DownloadFileAsync(official ?? (MirrorBase + "maven/" + rel), null,
                            dest, sha1, -1, ct).ConfigureAwait(false);
                    else
                        await DownloadFileAsync(official, MirrorBase + "maven/" + rel, dest, sha1, -1, ct, true)
                            .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    log("  预下载失败 " + lf.name + ": " + ex.Message);
                }

                ItemDone();
            }, ct).ConfigureAwait(false);
        }

        private static InstallerArtifact ArtifactOf(InstallerLibraryFile lf)
        {
            if (lf == null || lf.downloads == null) return null;
            return lf.downloads.artifact;
        }

        private static string RelativePathOf(InstallerLibraryFile lf)
        {
            InstallerArtifact art = ArtifactOf(lf);
            if (art != null && !string.IsNullOrEmpty(art.path)) return art.path;
            return MavenToPath(lf.name);
        }

        private async Task<bool> RunInstallerAsync(string javaExe, string jarPath, string targetDir,
            CancellationToken ct)
        {
            // 安装器下载库时经常出现单文件超时（镜像会重定向到第三方节点），
            // 失败后先自己把缺的库从官方 Maven 补进 libraries，再重试。
            bool mirror = sourceMode != SourceMode.Official;
            List<string> output = new List<string>();

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                if (ct.IsCancellationRequested) return false;

                if (attempt > 1)
                    log("  安装器重试 " + (attempt - 1) + "/2（" + (mirror ? "镜像源" : "官方源") + "）…");

                output.Clear();
                bool ok = await RunInstallerOnceAsync(javaExe, jarPath, targetDir, mirror, output, ct)
                    .ConfigureAwait(false);

                if (ok) return true;
                if (ct.IsCancellationRequested) return false;

                int seeded = await SeedFailedLibrariesAsync(targetDir, output, ct).ConfigureAwait(false);
                if (seeded > 0)
                {
                    log("  已从 Maven 补齐 " + seeded + " 个缺失的库，继续安装…");
                }
                else if (attempt == 2 && sourceMode == SourceMode.Auto)
                {
                    mirror = !mirror;
                }
            }

            return false;
        }

        private async Task<int> SeedFailedLibrariesAsync(string targetDir, List<string> output,
            CancellationToken ct)
        {
            // 安装器会先打印 "These libraries failed to download."，紧跟缺失坐标。
            int start = -1;
            for (int i = output.Count - 1; i >= 0; i--)
            {
                if (output[i].IndexOf("These libraries failed to download", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    start = i + 1;
                    break;
                }
            }
            if (start < 0) return 0;

            Regex coordPattern = new Regex(@"^[A-Za-z0-9_.\-]+:[A-Za-z0-9_.\-]+:[A-Za-z0-9_.\-]+(:[A-Za-z0-9_.\-]+)?(@[A-Za-z0-9]+)?$");
            List<string> coords = new List<string>();

            for (int i = start; i < output.Count; i++)
            {
                string line = output[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("There was an error", StringComparison.OrdinalIgnoreCase)) break;
                if (!coordPattern.IsMatch(line)) continue;
                coords.Add(line);
            }

            int count = 0;
            foreach (string coord in coords)
            {
                if (ct.IsCancellationRequested) break;

                string rel;
                try { rel = MavenToPath(coord); }
                catch { continue; }

                string dest = Path.Combine(targetDir, "libraries", rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(dest)) continue;

                try
                {
                    // NeoForge 的库不在 Maven Central 上，镜像更靠谱，所以镜像优先。
                    string mirrorUrl = MirrorBase + "maven/" + rel;
                    string officialUrl = "https://repo1.maven.org/maven2/" + rel;

                    if (sourceMode == SourceMode.Official)
                        await DownloadFileAsync(officialUrl, null, dest, null, -1, ct).ConfigureAwait(false);
                    else
                        await DownloadFileAsync(officialUrl, mirrorUrl, dest, null, -1, ct, true)
                            .ConfigureAwait(false);

                    log("    已补齐 " + coord);
                    count++;
                }
                catch (Exception ex)
                {
                    log("    补齐失败 " + coord + ": " + ex.Message);
                }
            }

            return count;
        }

        private async Task<bool> RunInstallerOnceAsync(string javaExe, string jarPath, string targetDir,
            bool useMirror, List<string> output, CancellationToken ct)
        {
            string args = "-jar \"" + jarPath + "\" --installClient \"" + targetDir + "\"";
            if (useMirror) args += " --mirror \"" + MirrorBase + "maven/\"";

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = javaExe;
            psi.Arguments = args;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.WorkingDirectory = Path.GetDirectoryName(jarPath);

            using (Process p = new Process())
            {
                p.StartInfo = psi;

                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    lock (output) output.Add(e.Data);
                    log("  " + e.Data);
                };

                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (string.IsNullOrEmpty(e.Data)) return;
                    lock (output) output.Add(e.Data);
                    log("  " + e.Data);
                };

                using (ct.Register(delegate
                {
                    try { if (!p.HasExited) p.Kill(); }
                    catch { }
                }))
                {
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    // 安装器偶尔会卡在一个没有超时的网络请求上，设个上限避免永远转圈。
                    bool exited = await Task.Run(delegate { return p.WaitForExit(20 * 60 * 1000); })
                        .ConfigureAwait(false);

                    if (!exited)
                    {
                        log("  安装器 20 分钟没有结束，已强制停止");
                        try { p.Kill(); } catch { }
                    }
                }

                p.WaitForExit();   // 确保异步输出全部读出来

                if (ct.IsCancellationRequested) return false;
                if (p.HasExited == false) return false;

                log("  安装器退出码: " + p.ExitCode);
                return p.ExitCode == 0;
            }
        }

        // ------------------------------------------------------------------
        // Fabric API / OptiFine
        // ------------------------------------------------------------------

        private async Task InstallFabricApiAsync(string gameVersion, string modsDir, string version,
            CancellationToken ct)
        {
            SetPhase("下载 Fabric API");

            string fileName = "fabric-api-" + version + ".jar";
            Directory.CreateDirectory(modsDir);

            // 旧版本的 Fabric API 会和新的重复加载，先收进备份目录而不是直接删。
            foreach (string old in Directory.GetFiles(modsDir, "fabric-api-*.jar"))
            {
                if (string.Equals(Path.GetFileName(old), fileName, StringComparison.OrdinalIgnoreCase)) continue;
                Interlocked.Increment(ref replacedCount);
                BackupExisting(old);
            }

            string rel = "net/fabricmc/fabric-api/fabric-api/" + version + "/" + fileName;
            string official = "https://maven.fabricmc.net/" + rel;
            string mirror = MirrorBase + "maven/" + rel;
            string dest = Path.Combine(modsDir, fileName);

            await DownloadFileAsync(official, mirror, dest, null, -1, ct).ConfigureAwait(false);

            log("Fabric API 已放入: " + dest);
        }

        public async Task<string> DownloadOptiFineAsync(string gameVersion, OptiFineInfo info,
            CancellationToken ct)
        {
            SetPhase("下载 OptiFine 安装器");

            string fileName = string.IsNullOrEmpty(info.filename)
                ? "OptiFine_" + gameVersion + "_" + info.type + "_" + info.patch + ".jar"
                : info.filename;

            string dir = Path.Combine(Path.GetTempPath(), "MinecraftDownloader", "installers");
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, fileName);

            string url = "https://bmclapi.bangbang93.com/optifine/"
                + Uri.EscapeDataString(gameVersion) + "/"
                + Uri.EscapeDataString(info.type) + "/"
                + Uri.EscapeDataString(info.patch);

            // BMCLAPI 的 OptiFine 下载节点经常抽风（超时、连接被重置），
            // 备用地址走 bmclapi2，失败时自动切换重试。
            string alt = "https://bmclapi2.bangbang93.com/optifine/"
                + Uri.EscapeDataString(gameVersion) + "/"
                + Uri.EscapeDataString(info.type) + "/"
                + Uri.EscapeDataString(info.patch);

            await DownloadFileAsync(url, alt, dest, null, -1, ct).ConfigureAwait(false);
            return dest;
        }

        private static void LaunchOptiFineInstaller(string javaExe, string jarPath)
        {
            string javaw = Path.Combine(Path.GetDirectoryName(javaExe), "javaw.exe");
            string exe = File.Exists(javaw) ? javaw : javaExe;

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "-jar \"" + jarPath + "\"";
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(jarPath);

            Process.Start(psi);
        }

        // ------------------------------------------------------------------
        // 下载
        // ------------------------------------------------------------------

        public async Task DownloadFileAsync(string url, string mirrorUrl, string dest,
            string sha1, long size, CancellationToken ct, bool mirrorFirst = false)
        {
            if (IsComplete(dest, sha1, size))
            {
                Interlocked.Increment(ref skippedCount);
                return;
            }

            Exception last = null;

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                string target = url;

                if (mirrorUrl != null && sourceMode != SourceMode.Official)
                {
                    // 镜像失败时下一次换回官方，避免一直撞同一个坏节点。
                    bool mirrorPreferred = preferMirror || mirrorFirst;
                    bool useMirror = mirrorPreferred ? (attempt % 2 == 1) : (attempt > 1);
                    if (useMirror) target = mirrorUrl;
                }

                bool failed = false;
                string reason = "";

                try
                {
                    // 小文件用短超时：镜像有时会重定向到很慢的第三方节点，
                    // 5 分钟才超时会让整个安装卡死。
                    int timeoutSeconds = TimeoutForSize(size);
                    await DownloadOnceAsync(target, dest, timeoutSeconds, ct).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(sha1) && !VerifySha1(dest, sha1))
                        throw new Exception("SHA1 校验失败");
                    return;
                }
                catch (OperationCanceledException ex)
                {
                    if (ct.IsCancellationRequested) throw;
                    last = ex;
                    failed = true;
                    reason = "超时";
                }
                catch (Exception ex)
                {
                    last = ex;
                    failed = true;
                    reason = ex.Message;
                }

                // C# 5 不允许在 catch 块里 await，重试等待放到 catch 之后。
                if (failed && attempt < 3)
                {
                    log("  重试 " + attempt + "/3: " + reason);
                    await Task.Delay(700 * attempt, ct).ConfigureAwait(false);
                }
            }

            throw new Exception("下载失败: " + url
                + (last != null ? " (" + last.Message + ")" : ""));
        }

        /// <summary>按文件大小给单个请求的超时：小文件快速失败换源，大文件宽松一些。</summary>
        private static int TimeoutForSize(long size)
        {
            long mb = size > 0 ? size / 1048576L : 8L;
            if (mb < 1) mb = 1;
            if (mb > 25) mb = 25;

            return (int)(60 + mb * 12);
        }

        private async Task DownloadOnceAsync(string url, string dest, int timeoutSeconds, CancellationToken ct)
        {
            string dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string part = dest + ".part";

            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                using (HttpResponseMessage resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();

                    using (Stream input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (FileStream output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        byte[] buffer = new byte[81920];
                        int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, read, timeout.Token).ConfigureAwait(false);
                        }
                    }
                }
            }

            if (File.Exists(dest))
            {
                // 已有同名文件但校验不符：先挪到备份目录，再放新文件，绝不直接删除。
                Interlocked.Increment(ref replacedCount);
                BackupExisting(dest);
                if (File.Exists(dest)) File.Delete(dest);
            }

            File.Move(part, dest);
        }

        /// <summary>
        /// 把即将被替换的旧文件移到「安装目录\.mcdl-backup\时间戳\」下，保留相对路径。
        /// 备份失败只记日志，不阻断安装（随后仍会删除旧文件）。
        /// </summary>
        private void BackupExisting(string dest)
        {
            try
            {
                if (!File.Exists(dest)) return;

                string root = backupRoot;
                if (root == null)
                {
                    string baseDir = !string.IsNullOrEmpty(targetDir)
                        ? targetDir
                        : (Path.GetDirectoryName(dest) ?? ".");

                    root = Path.Combine(baseDir, ".mcdl-backup", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    backupRoot = root;
                    log("发现已有文件与官方校验不一致，先备份再替换：" + root);
                }

                string rel = null;
                if (!string.IsNullOrEmpty(targetDir)
                    && dest.StartsWith(targetDir, StringComparison.OrdinalIgnoreCase))
                {
                    rel = dest.Substring(targetDir.Length).TrimStart(Path.DirectorySeparatorChar, '/');
                }
                if (string.IsNullOrEmpty(rel)) rel = Path.GetFileName(dest);

                string backupPath = Path.Combine(root, rel);
                string backupDir = Path.GetDirectoryName(backupPath);
                if (!string.IsNullOrEmpty(backupDir)) Directory.CreateDirectory(backupDir);

                File.Move(dest, backupPath);
                log("  已备份: " + rel);
            }
            catch (Exception ex)
            {
                log("  备份失败（仍会替换）: " + ex.Message);
            }
        }

        /// <summary>目标文件存在且内容与给定文本完全一致时返回 true。</summary>
        private static bool ContentEquals(string path, string text)
        {
            try
            {
                if (!File.Exists(path)) return false;
                return string.Equals(File.ReadAllText(path, Encoding.UTF8), text, StringComparison.Ordinal);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsComplete(string path, string sha1, long size)
        {
            if (!File.Exists(path)) return false;

            FileInfo fi = new FileInfo(path);
            if (size > 0 && fi.Length != size) return false;

            if (!string.IsNullOrEmpty(sha1))
            {
                try { return VerifySha1(path, sha1); }
                catch { return false; }
            }

            return true;
        }

        public static bool VerifySha1(string path, string expected)
        {
            if (string.IsNullOrEmpty(expected)) return true;

            using (SHA1 sha = SHA1.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return string.Equals(sb.ToString(), expected, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static readonly object NativeLock = new object();

        public static void ExtractNatives(string jarPath, string destDir)
        {
            // 原生库只有几个，串行解压，避免两线程同时写同一个 dll。
            lock (NativeLock)
            {
                Directory.CreateDirectory(destDir);

                using (ZipArchive zip = ZipFile.OpenRead(jarPath))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                        if (entry.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)) continue;

                        string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);

                        // LWJGL 3 的 natives jar 内部是 windows/x64/xxx.dll 这种层级。
                        // 老启动器按平铺目录找 dll，所以 .dll 一律解到 natives 根目录。
                        if (entry.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                            rel = Path.GetFileName(rel);

                        string dest = Path.Combine(destDir, rel);
                        string parent = Path.GetDirectoryName(dest);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                        // 已存在且大小一致就不再重写：重复安装时不会去碰正在被占用的 dll。
                        if (File.Exists(dest))
                        {
                            try
                            {
                                if (new FileInfo(dest).Length == entry.Length) continue;
                            }
                            catch { }
                        }

                        try
                        {
                            entry.ExtractToFile(dest, true);
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        private static List<string> ParseMavenVersions(string xml)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(xml)) return list;

            MatchCollection matches = Regex.Matches(xml, "<version>([^<]+)</version>");
            foreach (Match m in matches)
            {
                string v = m.Groups[1].Value.Trim();
                if (v.Length > 0) list.Add(v);
            }
            return list;
        }

        /// <summary>按数字段比较版本号，例如 26.3.0.101 &gt; 26.3.0.99。</summary>
        private static int CompareVersions(string a, string b)
        {
            string[] pa = Regex.Split(a ?? "", "[^0-9]+");
            string[] pb = Regex.Split(b ?? "", "[^0-9]+");
            int n = Math.Max(pa.Length, pb.Length);

            for (int i = 0; i < n; i++)
            {
                long x = 0, y = 0;
                if (i < pa.Length) long.TryParse(pa[i], out x);
                if (i < pb.Length) long.TryParse(pb[i], out y);
                if (x != y) return x < y ? -1 : 1;
            }

            return string.Compare(a, b, StringComparison.Ordinal);
        }

        /// <summary>安装器要求有 launcher_profiles.json，不存在时补一个最小骨架。</summary>
        private static void EnsureLauncherProfiles(string targetDir)
        {
            try
            {
                string path = Path.Combine(targetDir, "launcher_profiles.json");
                if (File.Exists(path)) return;

                string json = "{\"profiles\":{},\"settings\":{},\"version\":3}";
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static List<string> ListVersionDirs(string targetDir){
            List<string> list = new List<string>();
            try
            {
                string versions = Path.Combine(targetDir, "versions");
                if (Directory.Exists(versions))
                {
                    foreach (string d in Directory.GetDirectories(versions))
                        list.Add(Path.GetFileName(d));
                }
            }
            catch { }
            return list;
        }

        /// <summary>取文本，失败后重试（超时 60 秒/次，遇到用户取消立刻退出）。</summary>
        public async Task<string> GetTextWithRetryAsync(string url, int attempts, CancellationToken ct)
        {
            Exception last = null;

            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    return await GetTextAsync(url, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    last = ex;
                    if (ct.IsCancellationRequested) throw;
                }

                // C# 5 不允许在 catch 里 await，所以重试等待放在 catch 外面。
                if (i + 1 < attempts)
                    await Task.Delay(1500, ct).ConfigureAwait(false);
            }

            throw last;
        }

        public async Task<string> GetTextAsync(string url, CancellationToken ct)
        {            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(60));

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                using (HttpResponseMessage resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();

                    // 必须用 ResponseContentRead：让 60 秒超时把「读完响应体」也算进去。
                    // 否则对方发完头就卡住时，ReadAsStringAsync 会无限等待。
                    return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }

        public static T ParseJson<T>(string text)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser.Deserialize<T>(text);
        }

        private async Task<T> ParseJsonAsync<T>(string url, CancellationToken ct)
        {
            return ParseJson<T>(await GetTextAsync(url, ct).ConfigureAwait(false));
        }

        public static string Mirrorize(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (url.IndexOf("bangbang93.com", StringComparison.OrdinalIgnoreCase) >= 0) return null;

            const string libHost = "libraries.minecraft.net/";
            const string assetHost = "resources.download.minecraft.net/";
            const string forgeHost = "maven.minecraftforge.net/";
            const string neoHost = "maven.neoforged.net/releases/";
            const string fabricHost = "maven.fabricmc.net/";

            if (url.IndexOf(libHost, StringComparison.OrdinalIgnoreCase) >= 0)
                return MirrorBase + "libraries/" + url.Substring(url.IndexOf(libHost, StringComparison.OrdinalIgnoreCase) + libHost.Length);

            if (url.IndexOf(assetHost, StringComparison.OrdinalIgnoreCase) >= 0)
                return MirrorBase + "assets/" + url.Substring(url.IndexOf(assetHost, StringComparison.OrdinalIgnoreCase) + assetHost.Length);

            if (url.IndexOf(forgeHost, StringComparison.OrdinalIgnoreCase) >= 0)
                return MirrorBase + "maven/" + url.Substring(url.IndexOf(forgeHost, StringComparison.OrdinalIgnoreCase) + forgeHost.Length);

            if (url.IndexOf(neoHost, StringComparison.OrdinalIgnoreCase) >= 0)
                return MirrorBase + "maven/" + url.Substring(url.IndexOf(neoHost, StringComparison.OrdinalIgnoreCase) + neoHost.Length);

            if (url.IndexOf(fabricHost, StringComparison.OrdinalIgnoreCase) >= 0)
                return MirrorBase + "maven/" + url.Substring(url.IndexOf(fabricHost, StringComparison.OrdinalIgnoreCase) + fabricHost.Length);

            return null;
        }

        /// <summary>找 java.exe（不是 javaw），优先挑满足所需大版本里最低的那个。</summary>
        public static string FindJavaExe(string targetDir, int requiredMajor)
        {
            string best = null;
            int bestMajor = int.MaxValue;

            foreach (string candidate in CollectJavaExes(targetDir))
            {
                int major = ReadJavaMajor(candidate);
                if (major <= 0 || major < requiredMajor) continue;

                if (major < bestMajor)
                {
                    best = candidate;
                    bestMajor = major;
                }
            }

            return best;
        }

        /// <summary>读取 Java 大版本号（21、25、8…），失败返回 -1。</summary>
        public static int ReadJavaMajor(string javaExe)
        {
            try
            {
                if (string.IsNullOrEmpty(javaExe)) return -1;

                string bin = Path.GetDirectoryName(javaExe);
                string home = string.IsNullOrEmpty(bin) ? null : Path.GetDirectoryName(bin);
                if (string.IsNullOrEmpty(home)) return -1;

                string release = Path.Combine(home, "release");
                if (!File.Exists(release)) return -1;

                foreach (string line in File.ReadAllLines(release))
                {
                    string t = line.Trim();
                    if (!t.StartsWith("JAVA_VERSION=", StringComparison.OrdinalIgnoreCase)) continue;

                    string v = t.Substring("JAVA_VERSION=".Length).Trim().Trim('"');
                    if (v.StartsWith("1.")) v = v.Substring(2);

                    int dot = v.IndexOf('.');
                    if (dot > 0)
                    {
                        v = v.Substring(0, dot);
                    }
                    else
                    {
                        int plus = v.IndexOf('+');
                        if (plus > 0) v = v.Substring(0, plus);
                    }

                    int major;
                    return int.TryParse(v, out major) ? major : -1;
                }
            }
            catch { }
            return -1;
        }

        /// <summary>列出所有能找到的 java.exe（供界面提示与排错查看）。</summary>
        public static IList<string> ListJavas(string targetDir)
        {
            return new List<string>(CollectJavaExes(targetDir));
        }

        private static List<string> CollectJavaExes(string targetDir)
        {
            List<string> result = new List<string>();
            List<string> javaws = new List<string>();

            if (!string.IsNullOrEmpty(targetDir)) javaws.AddRange(SafeRuntimeJavas(targetDir));

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
                javaws.AddRange(SafeRuntimeJavas(Path.Combine(appData, ".minecraft")));

            javaws.AddRange(SafeJdkJavas());

            string javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrEmpty(javaHome))
                javaws.Add(Path.Combine(javaHome, "bin", "javaw.exe"));

            string pathVar = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathVar))
            {
                foreach (string dir in pathVar.Split(';'))
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    javaws.Add(Path.Combine(dir.Trim(), "javaw.exe"));
                }
            }

            foreach (string javaw in javaws)
            {
                if (string.IsNullOrEmpty(javaw)) continue;

                string dir = Path.GetDirectoryName(javaw);
                string exe = string.IsNullOrEmpty(dir) ? javaw : Path.Combine(dir, "java.exe");
                if (!File.Exists(exe)) exe = javaw;
                if (!File.Exists(exe)) continue;
                if (result.Any(x => string.Equals(x, exe, StringComparison.OrdinalIgnoreCase))) continue;

                result.Add(exe);
            }

            return result;
        }

        public static string FindJava(string targetDir)
        {
            string best = null;
            int bestMajor = 0;

            foreach (string candidate in CollectJavaExes(targetDir))
            {
                int major = ReadJavaMajor(candidate);
                if (major > bestMajor)
                {
                    best = candidate;
                    bestMajor = major;
                }
            }

            if (best != null) return best;

            // 读不到 release 文件时退回到「有就用」。
            foreach (string candidate in CollectJavaExes(targetDir))
            {
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }

        /// <summary>
        /// 描述一个 javaw.exe 对应的 Java：读取 runtime 目录下的 release 文件，
        /// 返回类似「Java 21.0.8（java-runtime-delta）」。读不到则返回 null。
        /// </summary>
        public static string DescribeJava(string javaExe)
        {
            try
            {
                if (string.IsNullOrEmpty(javaExe)) return null;

                string binDir = Path.GetDirectoryName(javaExe);
                if (string.IsNullOrEmpty(binDir)) return null;

                string home = Path.GetDirectoryName(binDir);
                if (string.IsNullOrEmpty(home)) return null;

                string component = Path.GetFileName(home);
                string version = null;

                string release = Path.Combine(home, "release");
                if (File.Exists(release))
                {
                    foreach (string line in File.ReadAllLines(release))
                    {
                        string t = line.Trim();
                        if (t.StartsWith("JAVA_VERSION=", StringComparison.OrdinalIgnoreCase))
                        {
                            version = t.Substring("JAVA_VERSION=".Length).Trim().Trim('"');
                            break;
                        }
                    }
                }

                if (version == null && string.IsNullOrEmpty(component)) return null;

                string result = version != null ? "Java " + version : "Java";
                if (!string.IsNullOrEmpty(component)) result += "（" + component + "）";
                return result;
            }
            catch { return null; }
        }

        private static bool RuntimeComponentExists(string targetDir, string component)
        {
            try
            {
                if (!string.IsNullOrEmpty(targetDir)
                    && Directory.Exists(Path.Combine(targetDir, "runtime", component)))
                    return true;

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return !string.IsNullOrEmpty(appData)
                    && Directory.Exists(Path.Combine(appData, ".minecraft", "runtime", component));
            }
            catch { return false; }
        }

        private static IEnumerable<string> SafeRuntimeJavas(string mcDir)
        {
            List<string> list = new List<string>();
            try
            {
                string runtime = Path.Combine(mcDir, "runtime");
                if (!Directory.Exists(runtime)) return list;

                foreach (string component in Directory.GetDirectories(runtime))
                {
                    list.Add(Path.Combine(component, "bin", "javaw.exe"));
                    try
                    {
                        foreach (string platform in Directory.GetDirectories(component))
                            list.Add(Path.Combine(platform, "bin", "javaw.exe"));
                    }
                    catch { }
                }
            }
            catch { }

            return list;
        }

        /// <summary>
        /// 扫描常见 JDK 安装目录（Program Files、LocalAppData\Programs、用户 .jdks），
        /// 返回其中一级子目录下的 javaw.exe。用于发现未加入 PATH 的 Java。
        /// </summary>
        private static IEnumerable<string> SafeJdkJavas()
        {
            List<string> list = new List<string>();

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            List<string> roots = new List<string>();

            try
            {
                if (!string.IsNullOrEmpty(programFiles))
                {
                    roots.Add(Path.Combine(programFiles, "Java"));
                    roots.Add(Path.Combine(programFiles, "Eclipse Adoptium"));
                    roots.Add(Path.Combine(programFiles, "Microsoft"));
                    roots.Add(Path.Combine(programFiles, "Zulu"));
                    roots.Add(Path.Combine(programFiles, "BellSoft"));
                    roots.Add(Path.Combine(programFiles, "Amazon Corretto"));
                    roots.Add(Path.Combine(programFiles, "Semeru"));
                    roots.Add(Path.Combine(programFiles, "AdoptOpenJDK"));
                }

                if (!string.IsNullOrEmpty(programFilesX86))
                {
                    roots.Add(Path.Combine(programFilesX86, "Java"));
                    roots.Add(Path.Combine(programFilesX86, "Eclipse Adoptium"));
                    roots.Add(Path.Combine(programFilesX86, "Zulu"));
                }

                if (!string.IsNullOrEmpty(localAppData))
                {
                    roots.Add(Path.Combine(localAppData, "Programs", "Java"));
                    roots.Add(Path.Combine(localAppData, "Programs", "Eclipse Adoptium"));
                }

                if (!string.IsNullOrEmpty(userProfile))
                    roots.Add(Path.Combine(userProfile, ".jdks"));
            }
            catch { }

            foreach (string root in roots)
            {
                try
                {
                    if (!Directory.Exists(root)) continue;

                    // 根目录本身可能就是一个 JDK（例如 ...\Programs\Java\bin）
                    list.Add(Path.Combine(root, "bin", "javaw.exe"));

                    foreach (string dir in Directory.GetDirectories(root))
                        list.Add(Path.Combine(dir, "bin", "javaw.exe"));
                }
                catch { }
            }

            return list;
        }

        private static async Task ForEachParallel<T>(IList<T> items, int maxDegree,
            Func<T, Task> body, CancellationToken ct)
        {
            using (SemaphoreSlim sem = new SemaphoreSlim(maxDegree))
            {
                Task[] tasks = new Task[items.Count];

                for (int i = 0; i < items.Count; i++)
                {
                    T item = items[i];
                    tasks[i] = Task.Run(async delegate
                    {
                        await sem.WaitAsync(ct).ConfigureAwait(false);
                        try { await body(item).ConfigureAwait(false); }
                        finally { sem.Release(); }
                    }, ct);
                }

                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
        }

        // ------------------------------------------------------------------
        // 进度
        // ------------------------------------------------------------------

        private void SetPhase(string name)
        {
            phase = name;
            Interlocked.Exchange(ref doneCount, 0);
            totalCount = 0;
            status(name);
            ReportProgress();
        }

        private void BeginPhase(string name, int total)
        {
            phase = name;
            Interlocked.Exchange(ref doneCount, 0);
            totalCount = total;
            status(name + " 0/" + total);
            ReportProgress();
        }

        private void ItemDone()
        {
            int done = Interlocked.Increment(ref doneCount);
            if (done == totalCount) status(phase + " " + done + "/" + totalCount);
            ReportProgress();
        }

        private void ReportProgress()
        {
            if (progressCb == null) return;

            ProgressInfo p = new ProgressInfo();
            p.Phase = phase;
            p.Done = Volatile.Read(ref doneCount);
            p.Total = totalCount;
            progressCb.Report(p);
        }
    }
}
