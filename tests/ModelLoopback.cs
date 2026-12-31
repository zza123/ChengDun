using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ChengDun {
    // Optional integration test. Only fixed fixtures over IPv4 loopback.
    internal static class ModelLoopback {
        static string Reply(NetworkStream stream,int index) {
            stream.ReadTimeout=5000;stream.WriteTimeout=5000;
            var header=new StringBuilder();
            while(!header.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal)){
                int b=stream.ReadByte();
                if(b<0 || header.Length>8192)throw new InvalidDataException();
                header.Append((char)b);
            }
            var lines=header.ToString().Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries);
            if(!lines.Contains("Authorization: Bearer fixture") ||
               !lines[0].StartsWith(index==0?"GET /v1/models ":"POST /v1/chat/completions "))throw new InvalidDataException();
            var length=lines.FirstOrDefault(l=>l.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
            int n=length==null?0:int.Parse(length.Split(':')[1]);
            if(n<0 || n>64000)throw new InvalidDataException();
            var body=Encoding.UTF8.GetString(new BinaryReader(stream).ReadBytes(n));
            string json=index==0?"{\"data\":[{\"id\":\"demo\"}]}":
                "{\"choices\":[{\"message\":{\"content\":\""+(index==1?"OK":"蓝色")+"\"}}]}";
            var bytes=Encoding.UTF8.GetBytes(json);
            string status=index==3?"302 Found\r\nLocation: /v1/unused":"200 OK";
            var head=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: "+bytes.Length+"\r\n\r\n");
            stream.Write(head,0,head.Length);stream.Write(bytes,0,bytes.Length);
            return body;
        }
        internal static void Run(Action<bool,string> ok) {
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            try {
                var url="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/v1";
                var listen=Task.Run(()=>{
                    var packets=new string[4];
                    for(int i=0;i<4;i++)using(var c=server.AcceptTcpClient())packets[i]=Reply(c.GetStream(),i);
                    return packets;
                });
                var token=CancellationToken.None;
                ok(PrivateModel.Models(url,"fixture",5,token).Single()=="demo","loopback model list");
                ok(PrivateModel.Ask(url,"demo","fixture","测试",null,5,token)=="OK","loopback text");
                var jpeg=Shell.DemoImage();
                ok(PrivateModel.Ask(url,"demo","fixture","颜色",jpeg,5,token)=="蓝色","loopback vision");
                bool refused=false;
                try {PrivateModel.Ask(url,"demo","fixture","redirect",null,5,token);} catch(InvalidOperationException){refused=true;}
                var bodies=listen.Result;
                ok(refused && !server.Pending(),"redirect refused without a second request");
                ok(bodies[0]=="" && bodies[1].Contains("测试") && !bodies[1].Contains("image_url") &&
                   bodies[2].Contains("data:image/jpeg;base64,"+Convert.ToBase64String(jpeg)) &&
                   bodies.All(x=>!x.Contains("fixture") && !x.Contains(":\\")),"wire format and exact approved image bytes");
            } finally {server.Stop();}
        }
    }
}
