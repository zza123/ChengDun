using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace ChengDun {
    internal sealed class PrivacyItem {
        public string Path {get;set;}
        public string Kind {get;set;}
        public string Reason {get;set;}
        public long Length {get;set;}
        public long ModifiedTicks {get;set;}
        public bool Image {get;set;}
        internal bool Scanned {get;set;}
        internal string Root {get;set;}
    }

    internal static class PrivacyCatalog {
        const int MaxDepth=8, MaxItems=5000;
        const int CloudMask=0x1000|0x40000|0x400000;
        const long MaxInputBytes=20L*1024*1024, MaxPixels=40000000L;
        static readonly string[] SecretDirs={".ssh",".gnupg",".aws",".azure",".kube",".docker","keychains","credentials","secrets","passwords","密钥","密码","凭据"};
        static readonly string[] SecretExt={".key",".pem",".pfx",".p12",".ppk",".kdbx",".keystore",".jks",".gpg",".asc",".pgp",".ovpn"};
        static readonly string[] SecretWords={"password","passwd","credential","secret","apikey","api_key","private_key","id_rsa","id_dsa","id_ecdsa","id_ed25519"};
        static readonly string[] SkipDirs={"node_modules",".git",".svn",".hg","__pycache__","$recycle.bin","system volume information","appdata","windows","program files","program files (x86)","programdata","packages"};
        static readonly string[][] Clues={
            new[]{"身份证件","身份证","护照","户口","驾驶证","行驶证","社保","医保","银行卡","证件","idcard","passport"},
            new[]{"财务资料","发票","报销","工资","薪资","银行","账单","合同","付款","税务","财报","转账","流水","invoice","receipt","salary","payslip","bank","statement","tax","contract","finance","payment"},
            new[]{"医疗资料","病历","诊断","体检","处方","医疗","医院","medical","hospital","health","prescription","diagnosis"},
            new[]{"工作资料","工作","周报","月报","日报","会议","纪要","绩效","考核","汇报","总结","方案","标书","客户","公司","简历","履历","员工","花名册","resume","payroll"},
            new[]{"项目资料","项目","源码","代码","开发","需求","设计","接口","部署","project","source","src","code","repo","api","spec","requirement"},
            new[]{"私人照片","家庭","照片","相册","截图","自拍","个人照片","selfie","photo","camera","dsc","img","screenshot"},
            new[]{"其他隐私","隐私","聊天","通讯","微信","日记","备忘","personal","private","chat","wechat","contacts","diary"}
        };
        static readonly Dictionary<string,string> Kinds=BuildKinds();

        static Dictionary<string,string> BuildKinds() {
            var d=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var e in new[]{".jpg",".jpeg",".png",".gif",".bmp",".webp",".tif",".tiff",".heic"}) d[e]="照片";
            foreach(var e in new[]{".doc",".docx",".xls",".xlsx",".ppt",".pptx",".pdf",".txt",".rtf",".md",".csv",".wps",".odt",".ods",".odp"}) d[e]="文档";
            foreach(var e in new[]{".mp4",".mov",".avi",".mkv",".wmv",".flv",".m4v",".3gp",".mpg",".mpeg"}) d[e]="视频";
            foreach(var e in new[]{".mp3",".wav",".flac",".m4a",".aac",".wma",".ogg"}) d[e]="音频";
            foreach(var e in new[]{".cs",".js",".ts",".py",".java",".c",".cpp",".h",".hpp",".go",".rs",".rb",".php",".html",".htm",".css",".xml",".json",".sql",".ps1",".sh",".bat",".vue",".swift",".kt"}) d[e]="代码";
            return d;
        }

        internal static PrivacyItem[] Scan(string root,int limit,CancellationToken token,out int skipped) {
            bool limited;
            return Scan(root,limit,token,out skipped,out limited);
        }
        internal static PrivacyItem[] Scan(string root,int limit,CancellationToken token,out int skipped,out bool limited) {
            skipped=0;
            limited=false;
            if(limit<=0) throw new ArgumentOutOfRangeException("limit");
            if(limit>MaxItems) limit=MaxItems;
            token.ThrowIfCancellationRequested();
            string full=ValidateRoot(root);
            long budget=Math.Min(100000L,Math.Max(2048L,(long)limit*64L));
            int visited=0, skip=0, kept=0;
            bool stop=false;
            var buckets=new List<PrivacyItem>[Clues.Length+1];
            for(int i=0;i<buckets.Length;i++) buckets[i]=new List<PrivacyItem>();
            var stack=new Stack<KeyValuePair<DirectoryInfo,int>>();
            stack.Push(new KeyValuePair<DirectoryInfo,int>(new DirectoryInfo(full),0));
            while(stack.Count>0 && !stop) {
                token.ThrowIfCancellationRequested();
                var frame=stack.Pop();
                IEnumerator<FileSystemInfo> en=null;
                try {
                    en=frame.Key.EnumerateFileSystemInfos().GetEnumerator();
                    while(true) {
                        token.ThrowIfCancellationRequested();
                        FileSystemInfo e;
                        try {if(!en.MoveNext()) break;e=en.Current;}
                        catch {limited=true;skip++;break;}
                        if(visited>=budget) {limited=true;skip++;stop=true;break;}
                        visited++;
                        FileAttributes a;
                        try {a=e.Attributes;} catch {limited=true;skip++;continue;}
                        if((a&FileAttributes.ReparsePoint)!=0 || (a&(FileAttributes.Hidden|FileAttributes.System))!=0 || Cloud(a)) {skip++;continue;}
                        string name=e.Name, path=e.FullName;
                        string rel=path.Substring(full.Length).TrimStart('\\');
                        if(Secret(rel,name)) {skip++;continue;}
                        int depth=frame.Value+1;
                        if((a&FileAttributes.Directory)!=0) {
                            if(SkipDir(name)) {skip++;continue;}
                            if(depth>=MaxDepth) {limited=true;skip++;continue;}
                            stack.Push(new KeyValuePair<DirectoryInfo,int>((DirectoryInfo)e,depth));
                            continue;
                        }
                        if(depth>MaxDepth) {limited=true;skip++;continue;}
                        string kind;
                        if(!Kinds.TryGetValue(Path.GetExtension(name),out kind)) continue;
                        var fi=e as FileInfo;
                        if(fi==null) continue;
                        long len,ticks;
                        try {len=fi.Length;ticks=fi.LastWriteTimeUtc.Ticks;} catch {limited=true;skip++;continue;}
                        string reason;
                        string category=Classify(Path.GetFileName(full)+"\\"+rel,kind,out reason);
                        var item=new PrivacyItem {Path=path,Kind=category,Reason=reason,
                            Length=len,ModifiedTicks=ticks,Image=IsImage(name),Scanned=true,Root=full};
                        int risk=Risk(category);
                        if(kept<limit) {
                            buckets[risk].Add(item);
                            kept++;
                        } else {
                            limited=true;skip++;
                            int low=-1;
                            for(int i=0;i<buckets.Length;i++)
                                if(buckets[i].Count>0) {low=i;break;}
                            if(low>=0 && risk>low) {
                                var bucket=buckets[low];
                                bucket.RemoveAt(bucket.Count-1);
                                buckets[risk].Add(item);
                            }
                        }
                    }
                } catch(OperationCanceledException){throw;} catch {limited=true;skip++;}
                  finally {if(en!=null) en.Dispose();}
            }
            skipped=skip;
            var items=new List<PrivacyItem>(kept);
            for(int i=0;i<buckets.Length;i++) items.AddRange(buckets[i]);
            items.Sort(delegate(PrivacyItem x,PrivacyItem y) {
                int c=StringComparer.OrdinalIgnoreCase.Compare(x.Path,y.Path);
                return c!=0?c:StringComparer.Ordinal.Compare(x.Path,y.Path);
            });
            return items.ToArray();
        }
        static int Risk(string kind) {
            for(int i=0;i<Clues.Length;i++)
                if(string.Equals(Clues[i][0],kind,StringComparison.Ordinal)) return Clues.Length-i;
            return 0;
        }
        static bool Cloud(FileAttributes a) {return ((int)a&CloudMask)!=0;}
        static bool IsImage(string name) {
            string e=Path.GetExtension(name);
            return string.Equals(e,".jpg",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e,".jpeg",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e,".png",StringComparison.OrdinalIgnoreCase);
        }
        static bool SkipDir(string name) {return Array.IndexOf(SkipDirs,name.ToLowerInvariant())>=0;}
        static bool Secret(string path,string name) {
            foreach(var part in path.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar))
                if(Array.IndexOf(SecretDirs,part.ToLowerInvariant())>=0) return true;
            string lower=name.ToLowerInvariant();
            if(lower==".env" || lower.StartsWith(".env.")) return true;
            if(Array.IndexOf(SecretExt,Path.GetExtension(lower))>=0) return true;
            foreach(var w in SecretWords) if(lower.Contains(w)) return true;
            return false;
        }
        static string Classify(string rel,string kind,out string reason) {
            string[] parts=rel.Split('\\');
            string name=parts[parts.Length-1].ToLowerInvariant();
            string lower=rel.ToLowerInvariant();
            string ext=Path.GetExtension(name);
            foreach(var clue in Clues)
                for(int i=1;i<clue.Length;i++)
                    if(ClueHit(name,clue[i])) {reason="文件名含“"+clue[i]+"”";return clue[0];}
            foreach(var clue in Clues)
                for(int i=1;i<clue.Length;i++)
                    if(ClueHit(lower,clue[i])) {reason="路径含“"+clue[i]+"”";return clue[0];}
            if(kind=="照片") {reason="扩展名 "+ext+"，常见照片文件";return "私人照片";}
            if(kind=="代码") {reason="扩展名 "+ext+"，常见代码文件";return "项目资料";}
            if(kind=="视频" || kind=="音频") {reason="扩展名 "+ext+"，常见"+kind+"文件";return "其他隐私";}
            reason="扩展名 "+ext+"，常见"+kind+"文件，未发现明显隐私特征";return "普通文件";
        }
        static bool AsciiWord(string text) {
            if(string.IsNullOrEmpty(text)) return false;
            for(int i=0;i<text.Length;i++) {
                char c=text[i];
                if(c<'a' || c>'z') return false;
            }
            return true;
        }
        static bool AsciiLetter(char c) {
            return (c>='a' && c<='z') || (c>='A' && c<='Z');
        }
        static bool ClueHit(string text,string clue) {
            if(string.IsNullOrEmpty(text) || string.IsNullOrEmpty(clue)) return false;
            if(!AsciiWord(clue)) return text.IndexOf(clue,StringComparison.Ordinal)>=0;
            int start=0;
            while(start<=text.Length-clue.Length) {
                int at=text.IndexOf(clue,start,StringComparison.Ordinal);
                if(at<0) return false;
                int end=at+clue.Length;
                if((at==0 || !AsciiLetter(text[at-1])) && (end>=text.Length || !AsciiLetter(text[end]))) return true;
                start=at+1;
            }
            return false;
        }
        static bool Local(string path) {
            return !string.IsNullOrWhiteSpace(path) && path.Length>=3 && char.IsLetter(path[0]) &&
                path[1]==':' && path[2]=='\\' && path.IndexOf(':',2)<0 && path.IndexOfAny(Path.GetInvalidPathChars())<0;
        }
        static bool Inside(string path,string dir) {
            string d=dir.TrimEnd('\\');
            return string.Equals(path,d,StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(d+"\\",StringComparison.OrdinalIgnoreCase);
        }
        static string Special(Environment.SpecialFolder folder) {
            try {return Environment.GetFolderPath(folder,Environment.SpecialFolderOption.DoNotVerify);}
            catch {return "";}
        }
        static bool SystemPath(string path) {
            foreach(var f in new[]{Special(Environment.SpecialFolder.Windows),Special(Environment.SpecialFolder.ProgramFiles),
                Special(Environment.SpecialFolder.ProgramFilesX86),Special(Environment.SpecialFolder.CommonApplicationData)})
                if(!string.IsNullOrEmpty(f) && Inside(path,f)) return true;
            return false;
        }
        static bool UserRoot(string path) {
            string profile=Special(Environment.SpecialFolder.UserProfile);
            if(string.IsNullOrEmpty(profile)) return false;
            profile=profile.TrimEnd('\\');
            string users=Path.GetDirectoryName(profile);
            if(string.Equals(path,profile,StringComparison.OrdinalIgnoreCase)) return true;
            if(string.IsNullOrEmpty(users)) return false;
            return string.Equals(path,users,StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetDirectoryName(path),users,StringComparison.OrdinalIgnoreCase);
        }
        static void Chain(string full,bool file) {
            string root=Path.GetPathRoot(full);
            string current=root;
            string[] parts=full.Substring(root.Length).Split('\\');
            for(int i=0;i<parts.Length;i++) {
                if(parts[i].Length==0) continue;
                current=Path.Combine(current,parts[i]);
                var a=File.GetAttributes(current);
                if((a&FileAttributes.ReparsePoint)!=0) throw new NotSupportedException("路径经过链接或重解析点。");
                if((a&(FileAttributes.Hidden|FileAttributes.System))!=0 || Cloud(a))
                    throw new NotSupportedException("不处理隐藏、系统或云占位路径。");
                bool last=i==parts.Length-1;
                if(last && file) {if((a&FileAttributes.Directory)!=0) throw new NotSupportedException("仅支持文件。");}
                else if((a&FileAttributes.Directory)==0) throw new NotSupportedException("仅支持目录。");
            }
        }
        static string ValidateRoot(string root) {
            if(string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root) || !Local(root))
                throw new NotSupportedException("仅支持本机固定磁盘上的非根目录。");
            string full=Path.GetFullPath(root);
            if(full.Length>3 && full.EndsWith("\\")) full=full.TrimEnd('\\');
            if(full.Length<=3) throw new NotSupportedException("不能扫描磁盘根目录。");
            if(new DriveInfo(full.Substring(0,1)).DriveType!=DriveType.Fixed)
                throw new NotSupportedException("仅支持本机固定磁盘。");
            Chain(full,false);
            if(SystemPath(full)) throw new NotSupportedException("不扫描系统目录。");
            if(UserRoot(full)) throw new NotSupportedException("不扫描用户根目录。");
            if(Secret(full,Path.GetFileName(full))) throw new NotSupportedException("不扫描凭据或密钥路径。");
            return full;
        }
        internal static byte[] Thumbnail(PrivacyItem item,int edge) {
            if(item==null || !item.Scanned || string.IsNullOrEmpty(item.Root))
                throw new NotSupportedException("仅支持对扫描结果中的照片生成缩略图。");
            if(!item.Image) throw new NotSupportedException("仅支持 JPG、JPEG 或 PNG 照片。");
            if(edge<1 || edge>2048) throw new ArgumentOutOfRangeException("edge");
            if(item.Length<=0 || item.Length>MaxInputBytes) throw new NotSupportedException("图片大小超出限制。");
            string root=ValidateRoot(item.Root);
            string path=item.Path;
            if(string.IsNullOrWhiteSpace(path) || !Local(path) || path.EndsWith("\\") ||
                !string.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase) ||
                !Inside(path,root) || string.Equals(path,root,StringComparison.OrdinalIgnoreCase) ||
                SystemPath(path) || UserRoot(path) || !IsImage(path))
                throw new NotSupportedException("不支持扫描目录之外或非 JPG/PNG 的路径。");
            Chain(path,true);
            var info=new FileInfo(path);
            if(!info.Exists || info.Length!=item.Length || info.LastWriteTimeUtc.Ticks!=item.ModifiedTicks)
                throw new InvalidOperationException("文件已变化，请重新扫描。");
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if(stream.Length!=item.Length || stream.Length>MaxInputBytes)
                    throw new InvalidOperationException("文件已变化或超出大小限制。");
                using(var source=Image.FromStream(stream,false,false)) {
                    if(source.Width<=0 || source.Height<=0 || (long)source.Width*source.Height>MaxPixels)
                        throw new NotSupportedException("图片像素数超出限制。");
                    if(source.RawFormat.Guid!=ImageFormat.Jpeg.Guid && source.RawFormat.Guid!=ImageFormat.Png.Guid)
                        throw new NotSupportedException("图片格式不受支持。");
                    int w=source.Width,h=source.Height;
                    double scale=Math.Min(1.0,(double)edge/Math.Max(w,h));
                    int tw=Math.Max(1,(int)Math.Round(w*scale)),th=Math.Max(1,(int)Math.Round(h*scale));
                    using(var target=new Bitmap(tw,th,PixelFormat.Format24bppRgb)) {
                        using(var g=Graphics.FromImage(target)) {
                            g.Clear(Color.White);
                            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                            g.SmoothingMode=SmoothingMode.HighQuality;
                            using(var attrs=new ImageAttributes()) {
                                attrs.SetWrapMode(WrapMode.TileFlipXY);
                                g.DrawImage(source,new Rectangle(0,0,tw,th),0,0,w,h,GraphicsUnit.Pixel,attrs);
                            }
                        }
                        var check=new FileInfo(path);
                        if(check.Length!=item.Length || check.LastWriteTimeUtc.Ticks!=item.ModifiedTicks)
                            throw new InvalidOperationException("文件已变化，请重新扫描。");
                        using(var output=new MemoryStream()) {
                            target.Save(output,ImageFormat.Jpeg);
                            return output.ToArray();
                        }
                    }
                }
            }
        }
    }
}
