using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Cache;
using System.Net.Security;
using System.Threading;
using System.Web.Script.Serialization;

namespace ChengDun {
    public static class PrivateModelTests {
        static Exception Catch(Action action) {
            try { action(); return null; } catch(Exception ex) { return ex; }
        }

        static bool IsChinese(string message) {
            if(string.IsNullOrEmpty(message) || !message.EndsWith("。",StringComparison.Ordinal)) return false;
            for(int i=0;i<message.Length;i++) {
                char c=message[i];
                if((c>='a' && c<='z') || (c>='A' && c<='Z') || (c>='0' && c<='9')) return false;
            }
            return true;
        }

        static void Accepts(string url,Action<bool,string> ok,string what) {
            Exception ex=Catch(delegate { PrivateModel.Validate(url); });
            ok(ex==null,what);
        }

        static void Rejects(Action action,Action<bool,string> ok,string what,params string[] forbidden) {
            Exception ex=Catch(action);
            bool good=ex!=null && IsChinese(ex.Message);
            if(good && forbidden!=null) {
                for(int i=0;i<forbidden.Length;i++) {
                    string value=forbidden[i];
                    if(!string.IsNullOrEmpty(value) &&
                       ex.Message.IndexOf(value,StringComparison.OrdinalIgnoreCase)>=0) {
                        good=false;
                        break;
                    }
                }
            }
            ok(good,what);
        }

        static void Cancelled(Action action,Action<bool,string> ok,string what) {
            Exception ex=Catch(action);
            ok(ex is OperationCanceledException && ex.Message=="请求已取消。",what);
        }

        static Dictionary<string,object> ParseObject(string json) {
            return (Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(json);
        }

        static void Validation(Action<bool,string> ok) {
            Accepts("https://api.example.com/v1",ok,"accepts HTTPS base URL");
            Accepts("https://api.example.com/v1/",ok,"accepts HTTPS base URL with trailing slash");
            Accepts("https://api.example.com/openai/v1",ok,"accepts HTTPS base path containing v1");
            Accepts("https://api.example.com:8443/v1",ok,"accepts HTTPS base URL with port");
            Accepts("http://localhost:8080/v1",ok,"accepts loopback HTTP localhost");
            Accepts("http://127.0.0.1:8080/v1",ok,"accepts loopback HTTP IPv4");
            Accepts("http://127.0.0.2/v1",ok,"accepts loopback HTTP IPv4 range");
            Accepts("http://[::1]:8080/v1",ok,"accepts loopback HTTP IPv6");
            Accepts("http://[::ffff:127.0.0.1]/v1",ok,"accepts mapped loopback HTTP IPv6");
            Accepts("http://LOCALHOST/v1",ok,"accepts loopback HTTP case-insensitive host");
            Accepts("https://127.0.0.1/v1",ok,"accepts loopback HTTPS");

            Rejects(delegate { PrivateModel.Validate(null); },ok,"rejects null base URL");
            Rejects(delegate { PrivateModel.Validate(""); },ok,"rejects empty base URL");
            Rejects(delegate { PrivateModel.Validate("   "); },ok,"rejects whitespace base URL");
            Rejects(delegate { PrivateModel.Validate("not-a-url"); },ok,"rejects malformed base URL");
            Rejects(delegate { PrivateModel.Validate("https://"); },ok,"rejects missing host");
            Rejects(delegate { PrivateModel.Validate("https:///v1"); },ok,"rejects empty host");
            Rejects(delegate { PrivateModel.Validate("http://api.example.com/v1"); },ok,
                "rejects plaintext remote HTTP without leaking URL","api.example.com","http");
            Rejects(delegate { PrivateModel.Validate("ftp://api.example.com/v1"); },ok,
                "rejects non-HTTP scheme","api.example.com","ftp");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com"); },ok,
                "rejects base URL without version path","api.example.com");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/"); },ok,
                "rejects base URL with root path");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v2"); },ok,
                "rejects base URL with wrong version path");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/V1"); },ok,
                "rejects base URL with uppercase version path");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1/chat/completions"); },ok,
                "rejects base URL already containing endpoint");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1?key=secret"); },ok,
                "rejects query string without leaking it","secret","key");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1#secret"); },ok,
                "rejects fragment without leaking it","secret");
            Rejects(delegate { PrivateModel.Validate("https://user:secret@api.example.com/v1"); },ok,
                "rejects user info without leaking it","secret","user");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1/../secret/v1"); },ok,
                "rejects dot-dot path without leaking it","secret");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1/./v1"); },ok,
                "rejects dot path");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1/.."); },ok,
                "rejects trailing dot-dot path");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1/."); },ok,
                "rejects trailing dot path");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com//v1"); },ok,
                "rejects duplicate slash before version path");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1//"); },ok,
                "rejects duplicate trailing slash");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/%76%31"); },ok,
                "rejects percent encoded path");
            Rejects(delegate { PrivateModel.Validate("http://localhost.evil.com/v1"); },ok,
                "rejects lookalike localhost","evil.com");
            Rejects(delegate { PrivateModel.Validate("http://0.0.0.0/v1"); },ok,
                "rejects unspecified address over HTTP");
            Rejects(delegate { PrivateModel.Validate("http://169.254.169.254/v1"); },ok,
                "rejects metadata address over HTTP");
            Rejects(delegate { PrivateModel.Validate("http://[::ffff:192.168.0.1]/v1"); },ok,
                "rejects mapped private address over HTTP");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1 "); },ok,
                "rejects trailing whitespace");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1\r\nX-Test: secret"); },ok,
                "rejects header injection without leaking it","secret");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com/v1\\secret"); },ok,
                "rejects backslash without leaking it","secret");
            Rejects(delegate { PrivateModel.Validate("http://localhost:0/v1"); },ok,
                "rejects zero port");
            Rejects(delegate { PrivateModel.Validate("https://api.example.com:99999/v1"); },ok,
                "rejects out-of-range port");
        }

        static void Endpoints(Action<bool,string> ok) {
            ok(PrivateModel.Endpoint("https://api.example.com/v1/","/models")=="https://api.example.com/v1/models",
                "models endpoint trims trailing slash");
            ok(PrivateModel.Endpoint("https://api.example.com/openai/v1","/chat/completions")==
                "https://api.example.com/openai/v1/chat/completions","chat endpoint keeps version prefix");
            ok(PrivateModel.Endpoint("http://127.0.0.1:8080/v1/","/models")=="http://127.0.0.1:8080/v1/models",
                "loopback endpoint trims trailing slash");
            Rejects(delegate { PrivateModel.Endpoint("http://api.example.com/v1","/models"); },ok,
                "endpoint rejects plaintext remote","api.example.com");
            Rejects(delegate { PrivateModel.Endpoint("https://api.example.com/v1","/secret"); },ok,
                "endpoint rejects unknown suffix without leaking it","secret");
        }

        static void RequestSecurity(Action<bool,string> ok) {
            var beforeCallback=ServicePointManager.ServerCertificateValidationCallback;
            var beforeProxy=WebRequest.DefaultWebProxy;
            HttpWebRequest post=PrivateModel.CreateRequest("https://api.example.com/v1/","POST","sk-test",30);
            ok(post.RequestUri.AbsoluteUri=="https://api.example.com/v1/chat/completions",
                "POST request appends chat completions");
            ok(post.Method=="POST","POST request uses POST");
            ok(post.Proxy==null,"POST request disables proxy");
            ok(!post.AllowAutoRedirect,"POST request disables redirects");
            ok(post.Timeout==30000 && post.ReadWriteTimeout==30000,"POST request applies both timeouts");
            ok(post.Credentials==null && !post.UseDefaultCredentials && !post.PreAuthenticate,
                "POST request does not use credentials");
            ok(post.CookieContainer==null,"POST request does not use cookies");
            ok(!post.KeepAlive && !post.Pipelined && !post.SendChunked,
                "POST request disables connection reuse and pipelining");
            ok(post.AutomaticDecompression==DecompressionMethods.None,
                "POST request disables automatic decompression");
            ok(post.CachePolicy.Level==RequestCacheLevel.NoCacheNoStore,
                "POST request disables caching");
            ok(post.MaximumResponseHeadersLength>0 && post.MaximumResponseHeadersLength<=64,
                "POST request bounds response headers");
            ok(post.Accept=="application/json" && post.ContentType=="application/json; charset=utf-8",
                "POST request sets JSON headers");
            ok(post.Headers["Authorization"]=="Bearer sk-test","POST request sends bearer key");
            ok(post.Headers["Cache-Control"]=="no-store","POST request disables cache headers");
            ok(ServicePointManager.ServerCertificateValidationCallback==beforeCallback,
                "request creation preserves certificate validation callback");
            ok(object.ReferenceEquals(WebRequest.DefaultWebProxy,beforeProxy),
                "request creation preserves global proxy setting");

            HttpWebRequest get=PrivateModel.CreateRequest("http://127.0.0.1:8080/v1","GET","",5);
            ok(get.RequestUri.AbsoluteUri=="http://127.0.0.1:8080/v1/models",
                "GET request appends models on loopback");
            ok(get.Method=="GET","GET request uses GET");
            ok(get.Proxy==null && !get.AllowAutoRedirect,"GET request disables proxy and redirects");
            ok(get.Timeout==5000 && get.ReadWriteTimeout==5000,"GET request applies both timeouts");
            ok(get.Headers["Authorization"]==null,"GET request omits empty authorization");
            ok(get.ContentType==null,"GET request does not set a request body content type");

            Rejects(delegate { PrivateModel.CreateRequest("https://api.example.com/v1","PUT","sk-secret",10); },ok,
                "request rejects unsupported method without leaking key","sk-secret");
            Rejects(delegate { PrivateModel.CreateRequest("http://api.example.com/v1","POST","sk-secret",10); },ok,
                "request rejects plaintext remote without leaking key","sk-secret","api.example.com");
            Rejects(delegate { PrivateModel.CreateRequest("https://api.example.com/v1","POST","sk-secret",0); },ok,
                "request rejects zero timeout without leaking key","sk-secret");
            Rejects(delegate { PrivateModel.CreateRequest("https://api.example.com/v1","POST","sk-secret",301); },ok,
                "request rejects oversized timeout without leaking key","sk-secret");
            Rejects(delegate { PrivateModel.CreateRequest("https://api.example.com/v1","POST","bad\r\nX-Secret: secret",10); },ok,
                "request rejects invalid key without leaking it","secret","X-Secret");
        }

        static void ChatBody(Action<bool,string> ok) {
            string prompt="描述 \"图片\"\n第二行";
            string json=PrivateModel.BuildChatBody("gpt-4o",prompt,null);
            Dictionary<string,object> root=ParseObject(json);
            ok((string)root["model"]=="gpt-4o","chat body includes model");
            ok(root.ContainsKey("stream") && (bool)root["stream"]==false,"chat body requests non-streaming");
            object[] messages=(object[])root["messages"];
            ok(messages.Length==1,"chat body has one message");
            Dictionary<string,object> message=(Dictionary<string,object>)messages[0];
            ok((string)message["role"]=="user","chat message role is user");
            ok((string)message["content"]==prompt,"chat body preserves prompt text");

            byte[] jpeg=new byte[]{0xff,0xd8,0xff,0x00,0x7f};
            json=PrivateModel.BuildChatBody("vision-model","看图",jpeg);
            root=ParseObject(json);
            messages=(object[])root["messages"];
            message=(Dictionary<string,object>)messages[0];
            object[] content=(object[])message["content"];
            ok(content.Length==2,"image chat body has text and image parts");
            Dictionary<string,object> text=(Dictionary<string,object>)content[0];
            Dictionary<string,object> image=(Dictionary<string,object>)content[1];
            ok((string)text["type"]=="text" && (string)text["text"]=="看图",
                "image chat body keeps text part");
            ok((string)image["type"]=="image_url","image chat body uses image_url part");
            Dictionary<string,object> imageUrl=(Dictionary<string,object>)image["image_url"];
            ok((string)imageUrl["url"]=="data:image/jpeg;base64,"+Convert.ToBase64String(jpeg),
                "image chat body uses JPEG data URI");

            json=PrivateModel.BuildChatBody("vision-model","空图",new byte[0]);
            root=ParseObject(json);
            message=(Dictionary<string,object>)((object[])root["messages"])[0];
            ok(message["content"] is string && (string)message["content"]=="空图",
                "empty JPEG is treated as no image");

            Rejects(delegate { PrivateModel.BuildChatBody(null,"secret",null); },ok,
                "chat body rejects null model without leaking prompt","secret");
            Rejects(delegate { PrivateModel.BuildChatBody("m",null,null); },ok,
                "chat body rejects null prompt");
            Rejects(delegate { PrivateModel.BuildChatBody("m"," ",null); },ok,
                "chat body rejects blank prompt");
            Rejects(delegate { PrivateModel.BuildChatBody("m",new string('x',PrivateModel.MaxPromptChars+1),null); },ok,
                "chat body rejects oversized prompt");
            Rejects(delegate { PrivateModel.BuildChatBody("m","secret",new byte[PrivateModel.MaxJpegBytes+1]); },ok,
                "chat body rejects oversized JPEG without leaking prompt","secret");
        }

        static void ChatParsing(Action<bool,string> ok) {
            string text=PrivateModel.ParseChatResponse(
                "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"你好\\n世界 \\\"引号\\\"\"}}]}");
            ok(text=="你好\n世界 \"引号\"","parses assistant plain text");

            text=PrivateModel.ParseChatResponse(
                "{\"id\":\"x\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"答案\",\"reasoning_content\":\"SECRET\"}}]}");
            ok(text=="答案" && text.IndexOf("SECRET",StringComparison.Ordinal)<0,
                "returns only assistant content and ignores reasoning");

            text=PrivateModel.ParseChatResponse(
                "{\"choices\":[{\"message\":{\"content\":\"无角色字段\"}}]}");
            ok(text=="无角色字段","accepts assistant content without role field");

            text=PrivateModel.ParseChatResponse(
                "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"第一段\"},{\"type\":\"text\",\"text\":\"第二段\"}]}}]}");
            ok(text=="第一段第二段","joins assistant text content parts");

            text=PrivateModel.ParseChatResponse(
                "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":[{\"type\":\"image_url\",\"image_url\":{\"url\":\"SECRET\"}},{\"type\":\"text\",\"text\":\"可见\"}]}}]}");
            ok(text=="可见" && text.IndexOf("SECRET",StringComparison.Ordinal)<0,
                "ignores non-text assistant content parts");

            Rejects(delegate { PrivateModel.ParseChatResponse(null); },ok,
                "chat parse rejects null response");
            Rejects(delegate { PrivateModel.ParseChatResponse(""); },ok,
                "chat parse rejects empty response");
            Rejects(delegate { PrivateModel.ParseChatResponse("{SECRET"); },ok,
                "chat parse rejects malformed JSON without leaking it","SECRET");
            Rejects(delegate { PrivateModel.ParseChatResponse("[]"); },ok,
                "chat parse rejects non-object root");
            Rejects(delegate { PrivateModel.ParseChatResponse("{}"); },ok,
                "chat parse rejects missing choices");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":{}}"); },ok,
                "chat parse rejects non-array choices");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[]}"); },ok,
                "chat parse rejects empty choices");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[null]}"); },ok,
                "chat parse rejects non-object choice");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{}]}"); },ok,
                "chat parse rejects missing message");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":\"SECRET\"}]}"); },ok,
                "chat parse rejects non-object message without leaking it","SECRET");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"user\",\"content\":\"SECRET\"}}]}"); },ok,
                "chat parse rejects non-assistant role without leaking it","SECRET");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\"}}]}"); },ok,
                "chat parse rejects missing content");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":null}}]}"); },ok,
                "chat parse rejects null content");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":123}}]}"); },ok,
                "chat parse rejects numeric content");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"\"}}]}"); },ok,
                "chat parse rejects empty content");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":[]}}]}"); },ok,
                "chat parse rejects empty content array");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":[{\"type\":\"image_url\",\"image_url\":{\"url\":\"SECRET\"}}]}}]}"); },ok,
                "chat parse rejects content array without text without leaking it","SECRET");
            Rejects(delegate { PrivateModel.ParseChatResponse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":123}]}}]}"); },ok,
                "chat parse rejects non-string text part");
        }

        static void ModelParsing(Action<bool,string> ok) {
            string[] models=PrivateModel.ParseModelsResponse(
                "{\"object\":\"list\",\"data\":[{\"id\":\"gpt-4o\"},{\"id\":\"local-model\"}]}");
            ok(models.Length==2 && models[0]=="gpt-4o" && models[1]=="local-model",
                "parses model identifiers in order");

            models=PrivateModel.ParseModelsResponse("{\"data\":[]}");
            ok(models!=null && models.Length==0,"accepts empty model list");

            models=PrivateModel.ParseModelsResponse(
                "{\"data\":[{\"id\":\"a\"},{\"id\":\"\"},{\"id\":\"   \"},{\"id\":123},null,{\"x\":\"y\"},{\"id\":\"a\"}]}");
            ok(models.Length==2 && models[0]=="a" && models[1]=="a",
                "skips invalid model entries and preserves duplicates");

            Rejects(delegate { PrivateModel.ParseModelsResponse(null); },ok,
                "model parse rejects null response");
            Rejects(delegate { PrivateModel.ParseModelsResponse(""); },ok,
                "model parse rejects empty response");
            Rejects(delegate { PrivateModel.ParseModelsResponse("{SECRET"); },ok,
                "model parse rejects malformed JSON without leaking it","SECRET");
            Rejects(delegate { PrivateModel.ParseModelsResponse("[]"); },ok,
                "model parse rejects non-object root");
            Rejects(delegate { PrivateModel.ParseModelsResponse("{}"); },ok,
                "model parse rejects missing data");
            Rejects(delegate { PrivateModel.ParseModelsResponse("{\"data\":null}"); },ok,
                "model parse rejects null data");
            Rejects(delegate { PrivateModel.ParseModelsResponse("{\"data\":\"SECRET\"}"); },ok,
                "model parse rejects non-array data without leaking it","SECRET");
        }

        static void OfflineArguments(Action<bool,string> ok) {
            Rejects(delegate { PrivateModel.Ask("http://api.example.com/v1","m","secret-key","secret-prompt",null,10,CancellationToken.None); },ok,
                "Ask rejects plaintext remote before network","secret-key","secret-prompt","api.example.com");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key","secret-prompt",null,0,CancellationToken.None); },ok,
                "Ask rejects zero timeout before network","secret-key","secret-prompt");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key","secret-prompt",null,-1,CancellationToken.None); },ok,
                "Ask rejects negative timeout before network","secret-key","secret-prompt");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key","secret-prompt",null,301,CancellationToken.None); },ok,
                "Ask rejects oversized timeout before network","secret-key","secret-prompt");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1",null,"secret-key","secret-prompt",null,10,CancellationToken.None); },ok,
                "Ask rejects null model before network","secret-key","secret-prompt");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1"," ","secret-key","secret-prompt",null,10,CancellationToken.None); },ok,
                "Ask rejects blank model before network","secret-key","secret-prompt");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1",new string('m',PrivateModel.MaxModelChars+1),"secret-key","secret-prompt",null,10,CancellationToken.None); },ok,
                "Ask rejects oversized model before network","secret-key","secret-prompt");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key",null,null,10,CancellationToken.None); },ok,
                "Ask rejects null prompt before network","secret-key");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key"," ",null,10,CancellationToken.None); },ok,
                "Ask rejects blank prompt before network","secret-key");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key",new string('p',PrivateModel.MaxPromptChars+1),null,10,CancellationToken.None); },ok,
                "Ask rejects oversized prompt before network","secret-key");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key","secret-prompt",new byte[PrivateModel.MaxJpegBytes+1],10,CancellationToken.None); },ok,
                "Ask rejects oversized JPEG before network","secret-key","secret-prompt");
            Rejects(delegate { PrivateModel.Ask("https://api.example.com/v1","m","bad\r\nX-Secret: secret","secret-prompt",null,10,CancellationToken.None); },ok,
                "Ask rejects invalid key before network","secret-prompt","X-Secret");

            using(var cts=new CancellationTokenSource()) {
                cts.Cancel();
                Cancelled(delegate { PrivateModel.Ask("https://api.example.com/v1","m","secret-key","secret-prompt",null,10,cts.Token); },ok,
                    "Ask honors pre-cancelled token before network");
            }

            Rejects(delegate { PrivateModel.Models("http://api.example.com/v1","secret-key",10,CancellationToken.None); },ok,
                "Models rejects plaintext remote before network","secret-key","api.example.com");
            Rejects(delegate { PrivateModel.Models("https://api.example.com/v1","secret-key",0,CancellationToken.None); },ok,
                "Models rejects zero timeout before network","secret-key");
            Rejects(delegate { PrivateModel.Models("https://api.example.com/v1","secret-key",-1,CancellationToken.None); },ok,
                "Models rejects negative timeout before network","secret-key");
            Rejects(delegate { PrivateModel.Models("https://api.example.com/v1","secret-key",301,CancellationToken.None); },ok,
                "Models rejects oversized timeout before network","secret-key");
            Rejects(delegate { PrivateModel.Models("https://api.example.com/v1","bad\r\nX-Secret: secret",10,CancellationToken.None); },ok,
                "Models rejects invalid key before network","X-Secret");
            using(var cts=new CancellationTokenSource()) {
                cts.Cancel();
                Cancelled(delegate { PrivateModel.Models("https://api.example.com/v1","secret-key",10,cts.Token); },ok,
                    "Models honors pre-cancelled token before network");
            }
        }

        public static void Run(Action<bool,string> ok) {
            if(ok==null) throw new ArgumentNullException("ok");
            Validation(ok);
            Endpoints(ok);
            RequestSecurity(ok);
            ChatBody(ok);
            ChatParsing(ok);
            ModelParsing(ok);
            OfflineArguments(ok);
        }
    }
}
