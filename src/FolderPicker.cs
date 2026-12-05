using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace McDownloader
{
    /// <summary>
    /// 用 Windows 自带的 IFileOpenDialog + FOS_PICKFOLDERS 打开文件夹选择窗口。
    /// 这样得到的是资源管理器风格的窗口（和「打开文件」同一个界面、带新建文件夹和地址栏），
    /// 而不是 .NET FolderBrowserDialog 那个老的树状小窗口。
    /// 仅依赖系统 shell32，不需要任何第三方库（Vista 及以上系统均支持）。
    /// </summary>
    internal static class FolderPicker
    {
        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        /// <summary>
        /// 弹出文件夹选择窗口。用户取消或出错时返回 null。
        /// </summary>
        public static string Show(IWin32Window owner, string title, string initialPath)
        {
            IFileOpenDialog dialog = null;
            IShellItem folder = null;
            IShellItem result = null;

            try
            {
                dialog = (IFileOpenDialog)new FileOpenDialogRCW();

                // 保留系统默认选项，再叠加文件夹模式
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);

                if (!string.IsNullOrEmpty(title)) dialog.SetTitle(title);
                dialog.SetOkButtonLabel("选择此文件夹");

                if (!string.IsNullOrEmpty(initialPath) && Directory.Exists(initialPath))
                {
                    Guid iid = typeof(IShellItem).GUID;
                    if (SHCreateItemFromParsingName(initialPath, IntPtr.Zero, ref iid, out folder) == 0
                        && folder != null)
                    {
                        dialog.SetFolder(folder);
                    }
                }

                IntPtr hwnd = owner != null ? owner.Handle : IntPtr.Zero;

                // 返回非 0 表示取消（ERROR_CANCELLED）或失败
                if (dialog.Show(hwnd) != 0) return null;

                dialog.GetResult(out result);
                if (result == null) return null;

                string path;
                result.GetDisplayName(SIGDN_FILESYSPATH, out path);

                if (string.IsNullOrEmpty(path)) return null;
                return path;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (result != null) Marshal.ReleaseComObject(result);
                if (folder != null) Marshal.ReleaseComObject(folder);
                if (dialog != null) Marshal.ReleaseComObject(dialog);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        [ComImport]
        [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRCW
        {
        }

        [ComImport]
        [Guid("d57c7288-d4ad-4768-be02-9d969532d960")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            // --- IModalWindow ---
            [PreserveSig]
            int Show(IntPtr parent);

            // --- IFileDialog ---
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);

            // --- IFileOpenDialog ---
            void GetResults(out IntPtr ppenum);
            void GetSelectedItems(out IntPtr ppsai);
        }

        [ComImport]
        [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }
    }
}
