using System;
using System.Collections.Generic;

namespace McDownloader
{
    // ---- Mojang 版本清单 ----

    public class VersionManifest
    {
        public LatestInfo latest;
        public List<VersionEntry> versions;
    }

    public class LatestInfo
    {
        public string release;
        public string snapshot;
    }

    public class VersionEntry
    {
        public string id;
        public string type;
        public string url;
        public string sha1;
        public string releaseTime;
    }

    // ---- 版本 JSON ----

    public class VersionJson
    {
        public string id;
        public string type;
        public string mainClass;
        public string inheritsFrom;
        public DownloadsInfo downloads;
        public AssetIndexInfo assetIndex;
        public List<LibraryInfo> libraries;
        public JavaVersionInfo javaVersion;
        public LoggingInfo logging;
    }

    public class DownloadsInfo
    {
        public DownloadInfo client;
        public DownloadInfo server;
    }

    public class DownloadInfo
    {
        public string url;
        public string sha1;
        public long size;
        public string path;
    }

    public class AssetIndexInfo
    {
        public string id;
        public string url;
        public string sha1;
        public long size;
        public long totalSize;
    }

    public class LibraryInfo
    {
        public string name;
        public string url;              // Fabric 风格：maven 仓库根地址
        public LibraryDownloadsInfo downloads;
        public List<RuleInfo> rules;
    }

    public class LibraryDownloadsInfo
    {
        public DownloadInfo artifact;
        public Dictionary<string, DownloadInfo> classifiers;
    }

    public class RuleInfo
    {
        public string action;
        public Dictionary<string, string> os;
        public Dictionary<string, bool> features;
    }

    public class JavaVersionInfo
    {
        public string component;
        public int majorVersion;
    }

    public class LoggingInfo
    {
        public LoggingClientInfo client;
    }

    public class LoggingClientInfo
    {
        public string argument;
        public LoggingFileInfo file;
    }

    public class LoggingFileInfo
    {
        public string id;
        public string url;
        public string sha1;
        public long size;
    }

    // ---- 资源索引 ----

    public class AssetIndexFile
    {
        public Dictionary<string, AssetObjectInfo> objects;
    }

    public class AssetObjectInfo
    {
        public string hash;
        public long size;
    }

    // ---- Fabric ----

    public class FabricLoaderEntry
    {
        public FabricLoaderInfo loader;
        public FabricIntermediaryInfo intermediary;
    }

    public class FabricLoaderInfo
    {
        public string version;
        public bool stable;
    }

    public class FabricIntermediaryInfo
    {
        public string version;
    }

    // ---- 加载器 ----

    public enum LoaderKind
    {
        Vanilla = 0,
        Fabric = 1,
        Forge = 2,
        NeoForge = 3
    }

    public class LoaderVersionInfo
    {
        public string Id;
        public string Label;

        public override string ToString()
        {
            return Label;
        }
    }

    public class ForgeBuildInfo
    {
        public string version;
        public string mcversion;
        public long build;
        public List<ForgeFileInfo> files;
    }

    public class ForgeFileInfo
    {
        public string format;
        public string category;
        public string hash;
    }

    public class OptiFineInfo
    {
        public string type;
        public string patch;
        public string mcversion;
        public string filename;
        public string forge;

        public override string ToString()
        {
            string t = type == null ? "" : type.Replace('_', ' ');
            string label = (t + " " + patch).Trim();
            if (!string.IsNullOrEmpty(filename) && filename.StartsWith("preview_", StringComparison.OrdinalIgnoreCase))
                label += "（预览）";
            return label;
        }
    }

    // ---- 安装器内部清单（Forge / NeoForge installer.jar 里的 version.json）----

    public class InstallerVersionFile
    {
        public List<InstallerLibraryFile> libraries;
    }

    public class InstallerLibraryFile
    {
        public string name;
        public InstallerDownloads downloads;
    }

    public class InstallerDownloads
    {
        public InstallerArtifact artifact;
    }

    public class InstallerArtifact
    {
        public string path;
        public string url;
        public string sha1;
        public long size;
    }

    // ---- 内部使用 ----

    public class LibraryFile
    {
        public string Name;
        public string Path;       // 相对 libraries/ 的路径，用 / 分隔
        public string Url;
        public string Sha1;
        public long Size;
        public bool Extract;      // 需要解压出原生库
    }

    public class VersionBundle
    {
        public string Raw;
        public VersionJson Json;
    }

    public class ProgressInfo
    {
        public string Phase;
        public int Done;
        public int Total;
    }
}
