using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;

namespace ChengDun {
    internal sealed class SavedHistory {
        internal int Days;
        internal bool KeepBaseline;
        internal TimelineEntry[] Events;
        internal NetworkBaseline Baseline;
        internal bool Pruned;
    }

    // One writer per account. The preferences and records form a single encrypted snapshot.
    internal sealed class HistoryVault : IDisposable {
        const int MaxBytes=16*1024*1024;
        const string Format="ChengDun.History.1";
        readonly string directory,file,temp;
        FileStream lease;
#if TEST
        internal Action BeforeCommit;
#endif
        bool invalid;
        internal bool Locked {get {return lease!=null;}}
        internal HistoryVault(string root) {
            if(string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root)) throw new ArgumentException();
            directory=Path.Combine(root,"ChengDun");
            file=Path.Combine(directory,"history-v1.bin");temp=file+".tmp";
        }
        void Acquire() {
            if(Locked)return;
            Directory.CreateDirectory(directory);
            if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0) throw new IOException();
            // A power loss can leave an empty lease file. Exclusivity comes from the
            // open handle, never from the mere existence of the marker.
            string marker=file+".lock";
            if(Exists(marker) && ((File.GetAttributes(marker)&FileAttributes.ReparsePoint)!=0 ||
                new FileInfo(marker).Length!=0))throw new IOException("Unexpected lock marker");
            lease=new FileStream(marker,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
        }
        static bool Exists(string path) {
            try {File.GetAttributes(path);return true;}
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
        }
        internal SavedHistory Open(DateTime now) {
            if(!Exists(file)) {
                if(!Exists(temp))return null;
                Acquire();
                if(!Exists(file))throw new InvalidDataException("Incomplete snapshot");
            }
            Acquire();
            invalid=true;
            if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
            byte[] raw;
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if(stream.Length<=0 || stream.Length>MaxBytes)throw new InvalidDataException();
                using(var reader=new BinaryReader(stream)) raw=reader.ReadBytes((int)stream.Length);
            }
            var plain=ProtectedData.Unprotect(raw,null,DataProtectionScope.CurrentUser);
            try {
                SavedHistory state=Decode(plain,now);
                if(File.Exists(temp)) File.Delete(temp);
                invalid=false;
                return state;
            } finally {Array.Clear(plain,0,plain.Length);}
        }
        static void Validate(int days,bool keep) {
            if(!(days==7 || days==30 || days==90 || days==0 && keep))throw new InvalidDataException();
        }
        static string Field(BinaryReader reader,int limit) {
            string value=reader.ReadString();
            if(value.Length>limit || value.IndexOf('\0')>=0)throw new InvalidDataException();
            return value;
        }
        static void Field(BinaryWriter writer,string value,int limit) {
            value=value??"";
            if(value.Length>limit || value.IndexOf('\0')>=0)throw new InvalidDataException();
            writer.Write(value);
        }
        internal static SavedHistory Decode(byte[] bytes,DateTime now) {
            if(bytes.Length>MaxBytes)throw new InvalidDataException();
            using(var reader=new BinaryReader(new MemoryStream(bytes,false),new UTF8Encoding(false,true))) {
                if(Field(reader,64)!=Format)throw new InvalidDataException();
                int days=reader.ReadInt32();bool keep=reader.ReadBoolean();
                Validate(days,keep);
                int count=reader.ReadInt32();
                if(count<0 || count>500 || (days==0 && count!=0))throw new InvalidDataException();
                var events=new TimelineEntry[count];
                for(int i=0;i<count;i++) {
                    var at=new DateTime(reader.ReadInt64(),DateTimeKind.Utc).ToLocalTime();
                    events[i]=new TimelineEntry {At=at,Category=Field(reader,32),Title=Field(reader,32768),
                        Detail=Field(reader,131072),Reviewed=reader.ReadBoolean(),Prior=true};
                }
                int n=reader.ReadInt32();
                if(n<0 || n>NetworkBaseline.Capacity || (!keep && n!=0))throw new InvalidDataException();
                var peers=new Peer[n];
                for(int i=0;i<n;i++)peers[i]=new Peer {Location=Field(reader,32768),Transport=Field(reader,3),
                    Address=Field(reader,80),Port=reader.ReadInt32(),Scope="公网",Start=now};
                if(reader.BaseStream.Position!=reader.BaseStream.Length)throw new InvalidDataException();
                var retained=events.Where(e=>e.At.ToUniversalTime()>=now.ToUniversalTime().AddDays(-days)).ToArray();
                return new SavedHistory {Days=days,KeepBaseline=keep,Events=retained,
                    Baseline=NetworkBaseline.Restore(peers),Pruned=retained.Length<count};
            }
        }
        internal void Save(Timeline timeline,NetworkBaseline model,int days,bool keep,DateTime now) {
            Validate(days,keep);
            if(invalid)throw new InvalidDataException();
            if(!Locked) {
                Acquire();
                if(Exists(file) || Exists(temp)) {
                    Dispose();throw new IOException("History changed");
                }
            }
            byte[] encrypted;
            using(var memory=new MemoryStream())
            using(var writer=new BinaryWriter(memory,new UTF8Encoding(false,true))) {
                writer.Write(Format);writer.Write(days);writer.Write(keep);
                var events=days==0?new TimelineEntry[0]:timeline.Arrivals
                    .Where(e=>e.At.ToUniversalTime()>=now.ToUniversalTime().AddDays(-days)).ToArray();
                writer.Write(events.Length);
                foreach(var e in events) {
                    writer.Write(e.At.ToUniversalTime().Ticks);
                    Field(writer,e.Category,32);Field(writer,e.Title,32768);Field(writer,e.Detail,131072);writer.Write(e.Reviewed);
                    if(memory.Length>MaxBytes)throw new InvalidDataException();
                }
                var endpoints=keep?model.Accepted:new BaselineRow[0];
                writer.Write(endpoints.Length);
                foreach(var p in endpoints) {
                    if(!Signature.LocalPath(p.Path))
                        throw new InvalidDataException("Only local paths can be retained");
                    Field(writer,p.Path,32768);Field(writer,p.Transport,3);Field(writer,p.Address,80);writer.Write(p.Port);
                    if(memory.Length>MaxBytes)throw new InvalidDataException();
                }
                writer.Flush();
                var plain=memory.ToArray();
                try {encrypted=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);}
                finally {Array.Clear(plain,0,plain.Length);}
            }
            if(encrypted.Length>MaxBytes)throw new InvalidDataException();
            bool created=false;
            try {
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    created=true;output.Write(encrypted,0,encrypted.Length);output.Flush(true);
                }
#if TEST
                if(BeforeCommit!=null)BeforeCommit();
#endif
                if(File.Exists(file)) File.Replace(temp,file,null);
                else File.Move(temp,file);
                created=false;
            } finally {if(created && File.Exists(temp))File.Delete(temp);}
        }
        internal void Delete() {
            if(!Locked)throw new InvalidOperationException();
            File.Delete(temp);File.Delete(file);
            invalid=false;Dispose();
        }
        public void Dispose() {if(lease!=null){lease.Dispose();lease=null;}}
    }
}
