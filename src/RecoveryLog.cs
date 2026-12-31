using System;
using System.IO;
using System.Globalization;
using System.Windows.Controls;

namespace ChengDun {
    internal sealed class RecoveryLog {
        readonly string dir,file;
        string expected;
        bool loaded;
        internal DateTime? Backup {get;private set;}
        internal DateTime? Drill {get;private set;}
        internal RecoveryLog(string root) {
            if(string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))throw new ArgumentException();
            dir=Path.Combine(root,"ChengDun");file=Path.Combine(dir,"recovery-dates.txt");
        }
        static string Stamp(DateTime? day) {return day.HasValue?day.Value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):"-";}
        static DateTime? Parse(string s) {
            if(s=="-")return null;
            DateTime date;
            if(!DateTime.TryParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))
                throw new InvalidDataException();
            return date;
        }
        static void Check(string path) {
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        string Read() {
            try {
                Check(dir);Check(file);
                using(var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(stream.Length>64)throw new InvalidDataException();
                    using(var reader=new StreamReader(stream))return reader.ReadToEnd();
                }
            }catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
        }
        internal void Load() {
            loaded=false;var data=Read();
            var parts=(data??"v1|-|-").Split('|');
            if(parts.Length!=3 || parts[0]!="v1")throw new InvalidDataException();
            var a=Parse(parts[1]);var b=Parse(parts[2]);
            if(data!=null && !a.HasValue && !b.HasValue)throw new InvalidDataException();
            Backup=a;Drill=b;expected=data;loaded=true;
        }
        internal void Save(DateTime? backup,DateTime? drill,DateTime today) {
            if((!backup.HasValue && !drill.HasValue) || backup>today.Date || drill>today.Date)throw new ArgumentException();
            Change("v1|"+Stamp(backup)+"|"+Stamp(drill));
            Backup=backup;Drill=drill;
        }
        internal void Delete(){Change(null);Backup=Drill=null;}
        void Change(string next) {
            if(!loaded)throw new IOException();
            Directory.CreateDirectory(dir);Check(dir);
            using(var lease=new FileStream(file+".lock",FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
                if(Read()!=expected)throw new IOException("Record changed");
                if(next==null)File.Delete(file);
                else {
                    string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                    bool created=false;
                    try {
                        using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                            created=true;
                            var bytes=System.Text.Encoding.ASCII.GetBytes(next);
                            f.Write(bytes,0,bytes.Length);f.Flush(true);
                        }
                        if(expected==null)File.Move(tmp,file);else File.Replace(tmp,file,null);
                        created=false;
                    }finally{if(created)File.Delete(tmp);}
                }
                expected=next;
            }
        }
        internal string Summary(DateTime today) {
            if(Backup>today || Drill>today)return "登记日期晚于今天，请核对系统时间。";
            if(!Backup.HasValue && !Drill.HasValue)return "尚未登记日期。";
            string status=(Backup.HasValue?"距上次备份 "+(today-Backup.Value).Days+" 天":"未登记备份")+
                (Drill.HasValue?"　·　距上次演练 "+(today-Drill.Value).Days+" 天":"　·　未登记恢复演练");
            if(Backup>Drill)status+="。备份晚于演练，建议抽查新版备份。";
            else if(!Drill.HasValue || (today-Drill.Value).Days>=90)status+="。建议安排恢复演练。";
            return status;
        }
    }
    public sealed partial class Shell {
        RecoveryLog recovery;
        void InitRecoveryLog() {
            try {recovery=new RecoveryLog(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));}
            catch(Exception) {
                DatesError();Enable("SaveDates",false);Enable("ReloadDates",false);return;
            }
            Click("SaveDates",SaveDates);Click("ReloadDates",LoadDates);
            Click("ClearDates",()=>{
                if(!Confirm("清除备份登记","只删除手动登记的两个日期。实际备份文件、时间线和基线均不受影响。"))return;
                try{recovery.Delete();LoadDates();}catch(Exception){DatesError();}
            });
            LoadDates();
        }
        void DatesError(){Set("RecoveryState","未能更新登记。请检查文件权限和格式，重新读取后再试。");}
        void LoadDates() {
            try {
                recovery.Load();
                Get<DatePicker>("BackupDate").SelectedDate=recovery.Backup;
                Get<DatePicker>("DrillDate").SelectedDate=recovery.Drill;
                Enable("ClearDates",recovery.Backup.HasValue || recovery.Drill.HasValue);
                Set("RecoveryState",recovery.Summary(DateTime.Today));
            }catch(Exception){DatesError();}
        }
        void SaveDates() {
            var a=Get<DatePicker>("BackupDate").SelectedDate;
            var b=Get<DatePicker>("DrillDate").SelectedDate;
            if((a==null && b==null) || a>DateTime.Today || b>DateTime.Today){
                Set("RecoveryState","请填写至少一个日期，不能晚于今天。");return;
            }
            if(!Confirm("保存备份登记","最近成功备份　"+(a.HasValue?a.Value.ToShortDateString():"未登记")+
                "\n最近恢复演练　"+(b.HasValue?b.Value.ToShortDateString():"未登记")+
                "\n\n仅将以上日期保存在本机，空白项会覆盖原日期。不会执行备份或恢复。"))return;
            try{recovery.Save(a,b,DateTime.Today);LoadDates();}catch(Exception){DatesError();}
        }
    }
}
