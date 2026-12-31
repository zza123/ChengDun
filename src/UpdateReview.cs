using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ChengDun {
    internal static class UpdateReview {
        internal static string Describe(int source,int operation,int result) {
            var origin=source==1?"组织管理的更新服务":source==2?"Windows Update":source==3?"其他更新服务":
                source==0?"系统默认服务（未指明）":"来源未知";
            string outcome=result==2?"成功":result==3?"部分出错":result==4?"失败":result==5?"已取消":"未确认结果";
            return origin+"　·　"+(operation==1?"安装":operation==2?"卸载":"操作")+outcome;
        }
        static void Release(object value) {
            if(value!=null && Marshal.IsComObject(value))Marshal.ReleaseComObject(value);
        }
        internal static string Recent() {
            dynamic session=null,search=null,list=null;
            try {
                session=Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session",true));
                search=session.CreateUpdateSearcher();search.Online=false;
                int count=Math.Min(5,(int)search.GetTotalHistoryCount());
                if(count==0)return "本机未返回 Windows 更新记录。";
                list=search.QueryHistory(0,count);
                var result=new List<string>();
                for(int i=0;i<count;i++) {
                    dynamic row=list[i];
                    try {
                        string title=((string)row.Title??"").Replace('\n',' ').Replace('\r',' ');
                        if(title.Length>110)title=title.Substring(0,110)+"…";
                        result.Add(((DateTime)row.Date).ToString("yyyy-MM-dd")+"　"+Describe((int)row.ServerSelection,
                            (int)row.Operation,(int)row.ResultCode)+"\n"+title);
                    } finally {Release((object)row);}
                }
                return string.Join("\n\n",result);
            } catch(Exception) {return "无法读取本机更新历史。请在 Windows 设置中检查更新记录。";}
            finally {Release((object)list);Release((object)search);Release((object)session);}
        }
        internal static bool Valid(string digest) {
            return digest!=null && digest.Length==64 && digest.All(Uri.IsHexDigit);
        }
        internal static bool ParseLine(string input,out string digest,out string name) {
            string line=(input??"").Trim();
            digest=line.Length<64?line:line.Substring(0,64);
            name="";
            if(!Valid(digest))return false;
            if(line.Length==64)return true;
            if(line[64]!=' ' && line[64]!='\t')return false;
            name=line.Substring(64).TrimStart();
            if(name.StartsWith("*"))name=name.Substring(1);
            return name.Length>0 && name.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !name.Any(char.IsControl);
        }
        internal static bool Matches(string path,string digest) {
            if(!Valid(digest))throw new ArgumentException();
            string local=Path.GetFullPath(path);
            Signature.CheckLocal(local);
            using(var file=new FileStream(local,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var sha=SHA256.Create())
                return String.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-",""),digest,StringComparison.OrdinalIgnoreCase);
        }
    }

    public sealed partial class Shell {
        void InitUpdateReview() {
            Click("UpdateHistory",ReadUpdateHistory);
            Click("ComparePackage",ComparePackage);
            Get<TextBox>("ExpectedHash").TextChanged+=(s,e)=>{
                string digest,name;
                string input=Get<TextBox>("ExpectedHash").Text;
                bool valid=UpdateReview.ParseLine(input,out digest,out name);
                Set("DigestResult",valid?(name==""?"":"清单文件　"+name):input.Length==0?"":"请粘贴 64 个十六进制字符或一行 SHA256SUMS 校验值及文件名。");
                Enable("ComparePackage",valid);
            };
        }
        async void ReadUpdateHistory() {
            Enable("UpdateHistory",false);Set("RecentUpdates","正在读取本机更新历史…");
            try {
                var result=await Task.Run(()=>UpdateReview.Recent());
                if(!disposed)Set("RecentUpdates",result);
            }catch(Exception){if(!disposed)Set("RecentUpdates","读取失败，请在 Windows 设置中核对。");}
            finally{if(!disposed)Enable("UpdateHistory",true);}
        }
        async void ComparePackage() {
            var input=Get<TextBox>("ExpectedHash");string digest,name;
            if(!UpdateReview.ParseLine(input.Text,out digest,out name))return;
            var dialog=new OpenFileDialog {Title="选择待核对的本机更新包",CheckFileExists=true,DereferenceLinks=false,
                Filter="安装包与归档|*.msi;*.exe;*.zip;*.msix;*.msu"};
            if(dialog.ShowDialog(Window)!=true)return;
            if(name!="" && !string.Equals(name,System.IO.Path.GetFileName(dialog.FileName),StringComparison.OrdinalIgnoreCase)){
                Set("DigestResult","所选文件名与清单不符，请核对后选择 "+name+"。");return;
            }
            input.IsEnabled=false;Enable("ComparePackage",false);
            Set("DigestResult","正在计算文件摘要…");
            try {
                var path=dialog.FileName;
                bool same=await Task.Run(()=>UpdateReview.Matches(path,digest));
                if(!disposed)Set("DigestResult",(same?"摘要一致。仍需确认参考值来源和发布者。":"摘要不一致。请勿安装，重新核对版本及下载来源。")+"\n"+path);
            }catch(Exception){if(!disposed)Set("DigestResult","未能读取文件。请检查权限、文件占用和本地路径。");}
            finally{if(!disposed){input.IsEnabled=true;Enable("ComparePackage",true);}}
        }
    }
}
