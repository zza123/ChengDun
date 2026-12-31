using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace ChengDun {
    // The helper accepts exactly one directory label. It is never opened or enumerated.
    // Returned records have a closed schema. No file names, command lines or arbitrary objects.
    internal static class CaptureWire {
        const int Limit=400000, Version=1;
        static readonly string[] Tags={null,"指定目录","密钥或凭据类路径","浏览器数据路径"};
        static readonly UTF8Encoding Strict=new UTF8Encoding(false,true);
        internal static byte[] Folder(string value) {
            if(value.Length>2048 || value.IndexOf('\0')>=0)throw new InvalidDataException();
            return Strict.GetBytes(value);
        }
        internal static string ParseFolder(byte[] data) {
            string value=Strict.GetString(data);
            Folder(value);
            return value;
        }
        internal static byte[] Encode(CaptureSample sample) {
            if(sample.Signals.Length>8192)throw new InvalidDataException();
            using(var ms=new MemoryStream())
            using(var w=new BinaryWriter(ms)) {
                w.Write(Version);w.Write(sample.Skipped);w.Write(sample.Lost);w.Write(sample.Failures);
                w.Write(sample.Signals.Length);
                foreach(var s in sample.Signals) {
                    w.Write(s.Pid);w.Write(s.At.Ticks);
                    int tag=Array.IndexOf(Tags,s.Category);
                    if(tag<0)throw new InvalidDataException();
                    w.Write((byte)tag);
                    if(tag!=0)continue;
                    if(s.Transport!="TCP" && s.Transport!="UDP")throw new InvalidDataException();
                    w.Write((byte)(s.Transport=="TCP"?6:17));
                    var bytes=IPAddress.Parse(s.Address).GetAddressBytes();
                    w.Write((byte)bytes.Length);w.Write(bytes);
                    w.Write(s.Port);w.Write(s.Bytes);
                }
                return ms.ToArray();
            }
        }
        internal static CaptureSample Decode(byte[] data) {
            using(var ms=new MemoryStream(data,false))
            using(var r=new BinaryReader(ms)) {
                if(data.Length>Limit || r.ReadInt32()!=Version)throw new InvalidDataException();
                var sample=new CaptureSample{Skipped=r.ReadInt32(),Lost=r.ReadInt32(),Failures=r.ReadInt32()};
                int n=r.ReadInt32();
                if(sample.Skipped<0 || sample.Lost< -1 || sample.Failures<0 || n<0 || n>8192)throw new InvalidDataException();
                sample.Signals=new Signal[n];
                for(int i=0;i<n;i++) {
                    var s=sample.Signals[i]=new Signal{Pid=r.ReadInt32(),At=new DateTime(r.ReadInt64(),DateTimeKind.Utc)};
                    int tag=r.ReadByte();
                    if(s.Pid<=4 || tag>=Tags.Length)throw new InvalidDataException();
                    s.Category=Tags[tag];
                    if(tag!=0)continue;
                    int protocol=r.ReadByte(),length=r.ReadByte();
                    if((protocol!=6 && protocol!=17) || (length!=4 && length!=16))throw new InvalidDataException();
                    var ip=new IPAddress(r.ReadBytes(length));
                    s.Transport=protocol==6?"TCP":"UDP";s.Address=ip.ToString();s.Port=r.ReadInt32();s.Bytes=r.ReadInt64();
                    if(!TcpSnapshot.IsPublic(ip) || s.Port<0 || s.Port>65535 || s.Bytes<1 || s.Bytes>1L<<50)
                        throw new InvalidDataException();
                }
                if(ms.Position!=ms.Length)throw new InvalidDataException();
                return sample;
            }
        }
        // All waits take place on a background thread. A dead or stalled UI must release ETW.
        static void Finish(Task io) {
            if(!io.Wait(10000))throw new TimeoutException();
        }
        static byte[] Read(Stream stream,int count) {
            var buffer=new byte[count];
            for(int i=0;i<count;) {
                var task=stream.ReadAsync(buffer,i,count-i);
                Finish(task);
                if(task.Result==0)throw new EndOfStreamException();
                i+=task.Result;
            }
            return buffer;
        }
        internal static byte[] Receive(Stream stream,int max=Limit) {
            int size=BitConverter.ToInt32(Read(stream,4),0);
            if(size<0 || size>max)throw new InvalidDataException();
            return Read(stream,size);
        }
        internal static void Send(Stream stream,byte[] body) {
            if(body.Length>Limit)throw new InvalidDataException();
            Finish(stream.WriteAsync(BitConverter.GetBytes(body.Length),0,4));
            if(body.Length!=0)Finish(stream.WriteAsync(body,0,body.Length));
        }
    }
}
