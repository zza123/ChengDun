using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ChengDun {
    internal sealed class FileReview {
        public string File,Status,Publisher,Hash,Note;
        public bool Verified;
        public DateTime Checked;
        internal void ComparePrevious(FileReview previous) {
            if(previous==null || previous.Hash==null || Hash==null ||
               !string.Equals(previous.File,File,StringComparison.OrdinalIgnoreCase)) return;
            Note=(previous.Hash==Hash?"与上次核验的文件摘要一致。":"与上次核验相比，文件摘要已变化。请核对是否刚更新。")+Note;
        }
    }

    internal static class Signature {
        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoW {
            public uint Size;
            public IntPtr Path,Handle,Subject;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData {
            public uint Size;
            public IntPtr Policy,Sip;
            public uint UI,Revocation,Choice;
            public IntPtr File;
            public uint Action;
            public IntPtr State,Url;
            public uint Flags,Context;
            public IntPtr Settings;
        }
        [DllImport("wintrust.dll",ExactSpelling=true)]
        static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
        [DllImport("wintrust.dll",ExactSpelling=true)]
        static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
        [DllImport("wintrust.dll",ExactSpelling=true)]
        static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data,uint index,int counter,uint counterIndex);
        [DllImport("wintrust.dll",ExactSpelling=true)]
        static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer,uint index);

        // Read the signer selected by this trust operation, while the provider still owns its state.
        static string Publisher(IntPtr state) {
            if(state==IntPtr.Zero) return null;
            var data=WTHelperProvDataFromStateData(state);
            if(data==IntPtr.Zero) return null;
            var signer=WTHelperGetProvSignerFromChain(data,0,0,0);
            if(signer==IntPtr.Zero) return null;
            var cert=WTHelperGetProvCertFromChain(signer,0);
            if(cert==IntPtr.Zero || Marshal.ReadInt32(cert)<IntPtr.Size*2) return null;
            var context=Marshal.ReadIntPtr(cert,IntPtr.Size);
            if(context==IntPtr.Zero) return null;
            using(var x=new X509Certificate2(context)) return x.GetNameInfo(X509NameType.SimpleName,false);
        }
        internal static void Describe(FileReview result,int code) {
            result.Verified=code==0;
            if(code==0) {
                result.Status="嵌入签名通过核验";
                result.Note="Windows 信任此签名。请继续核对发布者和获取渠道，签名不能证明程序行为安全。";
            } else if((uint)code==0x800B0100) {
                result.Status="未检测到嵌入签名";
                result.Note="文件可能未签名，或使用单独的安全目录签名。请对照发行方提供的文件摘要。";
            } else {
                result.Status=(uint)code==0x80096010?"签名摘要不匹配":"未能确认签名";
                result.Note="Windows 返回 0x"+code.ToString("X8")+"。请核对原始文件和来源，离线缓存不足也可能导致核验失败。";
            }
        }
        static void Verify(FileReview result,FileStream stream) {
            var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            var file=new FileInfoW{Size=(uint)Marshal.SizeOf(typeof(FileInfoW)),Handle=stream.SafeFileHandle.DangerousGetHandle()};
            // WTD_UI_NONE, WTD_CHOICE_FILE, WTD_REVOCATION_CHECK_NONE, WTD_CACHE_ONLY_URL_RETRIEVAL.
            var trust=new TrustData{Size=(uint)Marshal.SizeOf(typeof(TrustData)),UI=2,Choice=1,Flags=0x10|0x1000,Action=1};
            try {
                file.Path=Marshal.StringToCoTaskMemUni(result.File);
                trust.File=Marshal.AllocHGlobal((int)file.Size);
                Marshal.StructureToPtr(file,trust.File,false);
                try {
                    Describe(result,WinVerifyTrust(new IntPtr(-1),ref action,ref trust));
                    if(result.Verified) {
                        try {result.Publisher=Publisher(trust.State);}
                        catch(Exception) {result.Publisher=null;}
                    }
                } finally {
                    trust.Action=2;
                    WinVerifyTrust(new IntPtr(-1),ref action,ref trust);
                }
            } finally {
                if(trust.File!=IntPtr.Zero) Marshal.FreeHGlobal(trust.File);
                if(file.Path!=IntPtr.Zero) Marshal.FreeCoTaskMem(file.Path);
                GC.KeepAlive(stream);
            }
        }
        internal static bool LocalPath(string path) {
            return !string.IsNullOrWhiteSpace(path) && path.Length>=3 && char.IsLetter(path[0]) &&
                path[1]==':' && path[2]=='\\' && path.IndexOf(':',2)<0 && path.IndexOfAny(Path.GetInvalidPathChars())<0;
        }
        internal static bool ProgramFile(string path) {
            if(!LocalPath(path)) return false;
            var ext=Path.GetExtension(path);
            return string.Equals(ext,".exe",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext,".dll",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext,".sys",StringComparison.OrdinalIgnoreCase);
        }
        internal static void CheckLocal(string path) {
            if(!LocalPath(path) || new DriveInfo(path.Substring(0,1)).DriveType!=DriveType.Fixed)
                throw new NotSupportedException("仅支持本机固定磁盘上的文件。");
            string current=Path.GetPathRoot(path);
            foreach(var part in path.Substring(current.Length).Split('\\')) {
                current=Path.Combine(current,part);
                if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                    throw new NotSupportedException("路径经过链接或重解析点，未读取目标。");
            }
        }
        internal static FileReview Inspect(string path) {
            var r=new FileReview {File=path,Status="无法核验",Checked=DateTime.Now};
            try {
                if(!ProgramFile(path)) throw new NotSupportedException("请选择本机固定磁盘上的 EXE、DLL 或 SYS 文件。");
                r.File=Path.GetFullPath(path);
                CheckLocal(r.File);
                using(var stream=new FileStream(r.File,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    using(var sha=SHA256.Create()) r.Hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
                    stream.Position=0;
                    Verify(r,stream);
                }
            } catch(NotSupportedException e){r.Note=e.Message;}
              catch(UnauthorizedAccessException){r.Note="没有读取权限。";}
              catch(IOException){r.Note="文件已移除、被占用或暂时无法读取。";}
              catch(Exception){r.Note="本次 Windows 核验未完成。";}
            return r;
        }
    }
}
