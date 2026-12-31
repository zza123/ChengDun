using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ChengDun {
    public static class PrivacyCatalogTests {
        static bool Fails(Action action) {
            try {action();return false;} catch {return true;}
        }
        static bool ScanFails(string root) {
            int skipped;
            try {PrivacyCatalog.Scan(root,10,CancellationToken.None,out skipped);return false;} catch {return true;}
        }
        static void Write(string path,string text) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path,text);
        }
        static void MakeImage(string path,int w,int h) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var bmp=new Bitmap(w,h))
            using(var g=Graphics.FromImage(bmp)) {
                g.Clear(Color.FromArgb(40,120,200));
                using(var pen=new Pen(Color.White,2)) g.DrawLine(pen,0,0,w,h);
                bmp.Save(path,path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)?ImageFormat.Png:ImageFormat.Jpeg);
            }
        }
        static void DeleteTree(string dir) {
            if(!Directory.Exists(dir)) return;
            foreach(var f in Directory.GetFiles(dir,"*",SearchOption.AllDirectories)) File.SetAttributes(f,FileAttributes.Normal);
            foreach(var d in Directory.GetDirectories(dir,"*",SearchOption.AllDirectories)) File.SetAttributes(d,FileAttributes.Normal);
            Directory.Delete(dir,true);
        }
        public static void Run(Action<bool,string> ok) {
            if(ok==null) throw new ArgumentNullException("ok");
            string root=Path.GetFullPath(Path.Combine("build","privacy-"+Guid.NewGuid().ToString("N")));
            try {
                Directory.CreateDirectory(root);
                Write(Path.Combine(root,"身份证.jpg"),"x");
                Write(Path.Combine(root,"发票2024.pdf"),"x");
                Write(Path.Combine(root,"演示视频.mp4"),"x");
                Write(Path.Combine(root,"项目","main.cs"),"x");
                Write(Path.Combine(root,"notes.txt"),"abc");
                Write(Path.Combine(root,"家庭照片.jpg"),"x");
                Write(Path.Combine(root,"合同.pdf"),"x");
                Write(Path.Combine(root,"病历.pdf"),"x");
                Write(Path.Combine(root,"周报.docx"),"x");
                Write(Path.Combine(root,"聊天记录.txt"),"x");
                Write(Path.Combine(root,"animation.gif"),"x");
                Write(Path.Combine(root,"program.exe"),"x");
                Write(Path.Combine(root,".ssh","config.txt"),"x");
                Write(Path.Combine(root,"passwords.txt"),"x");
                Write(Path.Combine(root,"id_rsa.txt"),"x");
                string hiddenFile=Path.Combine(root,".hidden.txt");
                Write(hiddenFile,"x");
                File.SetAttributes(hiddenFile,File.GetAttributes(hiddenFile)|FileAttributes.Hidden);
                string hiddenDir=Path.Combine(root,"hidden-dir");
                Write(Path.Combine(hiddenDir,"secret-plan.txt"),"x");
                File.SetAttributes(hiddenDir,File.GetAttributes(hiddenDir)|FileAttributes.Hidden);
                string cloud=Path.Combine(root,"cloud.txt");
                Write(cloud,"x");
                bool cloudSet=true;
                try {File.SetAttributes(cloud,File.GetAttributes(cloud)|FileAttributes.Offline);} catch {cloudSet=false;}
                string deep=root;
                for(int i=0;i<9;i++) deep=Path.Combine(deep,"d"+i);
                Write(Path.Combine(deep,"deep.txt"),"x");
                MakeImage(Path.Combine(root,"大图.jpg"),120,80);
                MakeImage(Path.Combine(root,"小图.png"),40,20);
                Write(Path.Combine(root,"broken.jpg"),"not an image");
                int skipped;
                var items=PrivacyCatalog.Scan(root,100,CancellationToken.None,out skipped);
                var byName=items.ToDictionary(x=>Path.GetFileName(x.Path),StringComparer.OrdinalIgnoreCase);
                ok(byName.ContainsKey("身份证.jpg") && byName["身份证.jpg"].Image && byName["身份证.jpg"].Kind=="身份证件" && byName["身份证.jpg"].Reason.Contains("身份证"),"scan infers id document");
                ok(byName.ContainsKey("发票2024.pdf") && !byName["发票2024.pdf"].Image && byName["发票2024.pdf"].Kind=="财务资料" && byName["发票2024.pdf"].Reason.Contains("发票"),"scan infers invoice document");
                ok(byName.ContainsKey("家庭照片.jpg") && byName["家庭照片.jpg"].Kind=="私人照片" && byName["家庭照片.jpg"].Reason.Contains("家庭"),"scan infers family photo");
                ok(byName.ContainsKey("合同.pdf") && byName["合同.pdf"].Kind=="财务资料" && byName["合同.pdf"].Reason.Contains("合同"),"scan infers contract as finance");
                ok(byName.ContainsKey("病历.pdf") && byName["病历.pdf"].Kind=="医疗资料" && byName["病历.pdf"].Reason.Contains("病历"),"scan infers medical record");
                ok(byName.ContainsKey("周报.docx") && byName["周报.docx"].Kind=="工作资料" && byName["周报.docx"].Reason.Contains("周报"),"scan infers work report");
                ok(byName.ContainsKey("聊天记录.txt") && byName["聊天记录.txt"].Kind=="其他隐私" && byName["聊天记录.txt"].Reason.Contains("聊天"),"scan infers chat log");
                ok(byName.ContainsKey("演示视频.mp4") && byName["演示视频.mp4"].Kind=="其他隐私" && byName["演示视频.mp4"].Reason.Contains("视频"),"scan infers video");
                ok(byName.ContainsKey("main.cs") && byName["main.cs"].Kind=="项目资料" && byName["main.cs"].Reason.Contains("项目"),"scan infers project code");
                ok(byName.ContainsKey("notes.txt") && byName["notes.txt"].Kind=="普通文件" && byName["notes.txt"].Reason.Contains("文档") && byName["notes.txt"].Length==3 && byName["notes.txt"].ModifiedTicks==File.GetLastWriteTimeUtc(Path.Combine(root,"notes.txt")).Ticks,"scan records size and time only");
                ok(byName.ContainsKey("animation.gif") && byName["animation.gif"].Kind=="私人照片" && byName["animation.gif"].Reason.Contains("照片") && !byName["animation.gif"].Image,"only jpg/jpeg/png are images");
                ok(byName.ContainsKey("broken.jpg") && !byName.ContainsKey("program.exe") && !byName.ContainsKey("config.txt") && !byName.ContainsKey("passwords.txt") && !byName.ContainsKey("id_rsa.txt") && !byName.ContainsKey(".hidden.txt") && !byName.ContainsKey("secret-plan.txt") && !byName.ContainsKey("deep.txt"),"scan skips non-candidates, hidden, credential and deep entries");
                ok(cloudSet ? !byName.ContainsKey("cloud.txt") : true,"cloud placeholder skipped");
                ok(skipped>=6,"skipped entries counted");
                int ignored;
                var limited=PrivacyCatalog.Scan(root,2,CancellationToken.None,out ignored);
                ok(limited.Length==2,"scan respects limit");
                bool cancelled=false;
                using(var cts=new CancellationTokenSource()) {
                    cts.Cancel();
                    try {PrivacyCatalog.Scan(root,10,cts.Token,out ignored);} catch(OperationCanceledException) {cancelled=true;}
                }
                ok(cancelled,"cancelled scan rejected");
                bool badLimit=false;
                try {PrivacyCatalog.Scan(root,0,CancellationToken.None,out ignored);} catch(ArgumentOutOfRangeException) {badLimit=true;}
                ok(badLimit,"invalid limit rejected");
                ok(ScanFails(Path.GetPathRoot(root)),"drive root rejected");
                ok(ScanFails(@"\\server\share\dir"),"unc root rejected");
                ok(ScanFails("relative"),"relative root rejected");
                ok(ScanFails(Path.Combine(root,"身份证.jpg")),"file root rejected");
                ok(ScanFails(Path.Combine(root,"missing")),"missing root rejected");
                ok(ScanFails(hiddenDir),"hidden root rejected");
                string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if(!string.IsNullOrEmpty(win)) ok(ScanFails(win),"system directory rejected");
                string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if(!string.IsNullOrEmpty(profile)) ok(ScanFails(profile),"user root rejected");
                var big=byName["大图.jpg"];
                var small=byName["小图.png"];
                ok(big.Image && big.Length==new FileInfo(big.Path).Length,"image candidate metadata");
                byte[] thumb=PrivacyCatalog.Thumbnail(big,40);
                ok(thumb!=null && thumb.Length>2 && thumb[0]==0xFF && thumb[1]==0xD8,"thumbnail is jpeg");
                using(var ms=new MemoryStream(thumb)) using(var img=Image.FromStream(ms)) {
                    ok(img.RawFormat.Guid==ImageFormat.Jpeg.Guid && img.Width==40 && img.Height==27,"thumbnail scaled to edge");
                    ok(Encoding.ASCII.GetString(thumb).IndexOf("Exif",StringComparison.OrdinalIgnoreCase)<0,"thumbnail has no exif");
                }
                using(var ms2=new MemoryStream(PrivacyCatalog.Thumbnail(small,100))) using(var img2=Image.FromStream(ms2)) {
                    ok(img2.Width==40 && img2.Height==20,"thumbnail does not upscale");
                }
                var gif=byName["animation.gif"];
                ok(Fails(()=>PrivacyCatalog.Thumbnail(gif,64)),"gif rejected for thumbnail");
                var broken=byName["broken.jpg"];
                ok(Fails(()=>PrivacyCatalog.Thumbnail(broken,64)),"invalid image rejected");
                ok(Fails(()=>PrivacyCatalog.Thumbnail(null,64)),"null item rejected");
                ok(Fails(()=>PrivacyCatalog.Thumbnail(big,0)) && Fails(()=>PrivacyCatalog.Thumbnail(big,-5)),"invalid edge rejected");
                var forged=new PrivacyItem{Path=big.Path,Kind=big.Kind,Reason=big.Reason,Length=big.Length,ModifiedTicks=big.ModifiedTicks,Image=true};
                ok(Fails(()=>PrivacyCatalog.Thumbnail(forged,64)),"unscanned item rejected");
                var moved=new PrivacyItem{Path=big.Path,Kind=big.Kind,Reason=big.Reason,Length=big.Length,ModifiedTicks=big.ModifiedTicks,Image=true,Scanned=true,Root=big.Root};
                moved.Path=@"\\server\share\photo.jpg";
                ok(Fails(()=>PrivacyCatalog.Thumbnail(moved,64)),"external unc path rejected");
                moved.Path="photo.jpg";
                ok(Fails(()=>PrivacyCatalog.Thumbnail(moved,64)),"relative thumbnail path rejected");
                moved.Path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"x.jpg");
                ok(Fails(()=>PrivacyCatalog.Thumbnail(moved,64)),"system thumbnail path rejected");
                var changed=new PrivacyItem{Path=big.Path,Kind=big.Kind,Reason=big.Reason,Length=big.Length+1,ModifiedTicks=big.ModifiedTicks,Image=true,Scanned=true,Root=big.Root};
                ok(Fails(()=>PrivacyCatalog.Thumbnail(changed,64)),"changed size rejected");
                changed.Length=big.Length;changed.ModifiedTicks=big.ModifiedTicks+1;
                ok(Fails(()=>PrivacyCatalog.Thumbnail(changed,64)),"changed time rejected");
                File.SetLastWriteTimeUtc(big.Path,DateTime.UtcNow.AddMinutes(5));
                ok(Fails(()=>PrivacyCatalog.Thumbnail(big,64)),"modified file rejected");
            } finally {
                try {DeleteTree(root);} catch {}
            }
        }
    }
}
