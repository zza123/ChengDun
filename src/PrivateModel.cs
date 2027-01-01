using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ChengDun {
    internal static class PrivateModel {
        internal const int MaxPromptChars = 64 * 1024;
        internal const int MaxModelChars = 256;
        internal const int MaxKeyChars = 4096;
        internal const int MaxJpegBytes = 10 * 1024 * 1024;
        internal const int MaxResponseBytes = 4 * 1024 * 1024;
        internal const int MinTimeoutSeconds = 1;
        internal const int MaxTimeoutSeconds = 300;
        internal const int MaxUrlChars = 2048;

        internal sealed class ModelException : InvalidOperationException {
            public ModelException(string message) : base(message) { }
        }

        internal static string Ask(string baseUrl,string model,string key,string prompt,byte[] jpeg,int timeoutSeconds,CancellationToken token) {
            Validate(baseUrl);
            CheckTimeout(timeoutSeconds);
            CheckModel(model);
            CheckPrompt(prompt);
            CheckKey(key);
            if(jpeg!=null && jpeg.Length>MaxJpegBytes) throw new InvalidOperationException("请求内容过大。");
            if(token.IsCancellationRequested) throw new OperationCanceledException("请求已取消。");
            try {
                string body=BuildChatBody(model,prompt,jpeg);
                return ParseChatResponse(Send(baseUrl,"/chat/completions","POST",key,body,timeoutSeconds,token));
            } catch(OperationCanceledException) {
                throw new OperationCanceledException("请求已取消。");
            } catch(ModelException) {
                throw;
            } catch(Exception) {
                if(token.IsCancellationRequested) throw new OperationCanceledException("请求已取消。");
                throw new InvalidOperationException("私有模型请求失败。");
            }
        }

        internal static string[] Models(string baseUrl,string key,int timeoutSeconds,CancellationToken token) {
            Validate(baseUrl);
            CheckTimeout(timeoutSeconds);
            CheckKey(key);
            if(token.IsCancellationRequested) throw new OperationCanceledException("请求已取消。");
            try {
                string json=Send(baseUrl,"/models","GET",key,null,timeoutSeconds,token);
                return ParseModelsResponse(json);
            } catch(OperationCanceledException) {
                throw new OperationCanceledException("请求已取消。");
            } catch(ModelException) {
                throw;
            } catch(Exception) {
                if(token.IsCancellationRequested) throw new OperationCanceledException("请求已取消。");
                throw new InvalidOperationException("私有模型请求失败。");
            }
        }

        internal static void Validate(string baseUrl) {
            if(baseUrl==null || baseUrl.Length==0 || baseUrl.Length>MaxUrlChars)
                throw new InvalidOperationException("接口地址无效。");
            for(int i=0;i<baseUrl.Length;i++) {
                char c=baseUrl[i];
                if(c<=0x20 || c>=0x7f) throw new InvalidOperationException("接口地址无效。");
            }
            if(baseUrl.IndexOf('\\')>=0 || baseUrl.IndexOf('?')>=0 || baseUrl.IndexOf('#')>=0 ||
               baseUrl.IndexOf('@')>=0 || baseUrl.IndexOf('%')>=0)
                throw new InvalidOperationException("接口地址无效。");
            int schemeEnd=baseUrl.IndexOf("://",StringComparison.Ordinal);
            if(schemeEnd<=0) throw new InvalidOperationException("接口地址无效。");
            string scheme=baseUrl.Substring(0,schemeEnd);
            bool https=string.Equals(scheme,"https",StringComparison.OrdinalIgnoreCase);
            bool http=string.Equals(scheme,"http",StringComparison.OrdinalIgnoreCase);
            if(!https && !http) throw new InvalidOperationException("接口地址必须使用加密连接。");
            Uri uri;
            try {
                uri=new Uri(baseUrl,UriKind.Absolute);
            } catch(Exception) {
                throw new InvalidOperationException("接口地址无效。");
            }
            if(!uri.IsAbsoluteUri || string.IsNullOrEmpty(uri.Host) ||
               !string.Equals(uri.Scheme,scheme,StringComparison.OrdinalIgnoreCase) ||
               uri.UserInfo.Length!=0 || uri.Query.Length!=0 || uri.Fragment.Length!=0 ||
               uri.Port<=0 || uri.HostNameType==UriHostNameType.Unknown)
                throw new InvalidOperationException("接口地址无效。");
            if(!https && !IsLoopback(uri))
                throw new InvalidOperationException("接口地址必须使用加密连接。");
            int pathStart=baseUrl.IndexOf('/',schemeEnd+3);
            if(pathStart<0) throw new InvalidOperationException("接口地址必须包含版本路径。");
            string rawPath=baseUrl.Substring(pathStart);
            if(rawPath.Length==0 || rawPath[0]!='/' ||
               rawPath.IndexOf("//",StringComparison.Ordinal)>=0 ||
               rawPath.IndexOf("/./",StringComparison.Ordinal)>=0 ||
               rawPath.IndexOf("/../",StringComparison.Ordinal)>=0 ||
               rawPath.EndsWith("/.",StringComparison.Ordinal) ||
               rawPath.EndsWith("/..",StringComparison.Ordinal))
                throw new InvalidOperationException("接口地址无效。");
            string trimmed=rawPath;
            if(trimmed.Length>1 && trimmed[trimmed.Length-1]=='/')
                trimmed=trimmed.Substring(0,trimmed.Length-1);
            if(trimmed.Length<=1) throw new InvalidOperationException("接口地址必须包含版本路径。");
            string[] segments=trimmed.Substring(1).Split('/');
            for(int i=0;i<segments.Length;i++) {
                string segment=segments[i];
                if(segment.Length==0 || segment=="." || segment=="..")
                    throw new InvalidOperationException("接口地址无效。");
                for(int j=0;j<segment.Length;j++) {
                    char c=segment[j];
                    bool allowed=(c>='a' && c<='z') || (c>='A' && c<='Z') ||
                        (c>='0' && c<='9') || c=='-' || c=='.' || c=='_' || c=='~';
                    if(!allowed) throw new InvalidOperationException("接口地址无效。");
                }
            }
            if(!string.Equals(segments[segments.Length-1],"v1",StringComparison.Ordinal))
                throw new InvalidOperationException("接口地址必须包含版本路径。");
        }

        static bool IsLoopback(Uri uri) {
            if(uri.HostNameType==UriHostNameType.IPv4 || uri.HostNameType==UriHostNameType.IPv6) {
                string host=uri.DnsSafeHost;
                if(host.Length>2 && host[0]=='[' && host[host.Length-1]==']')
                    host=host.Substring(1,host.Length-2);
                IPAddress address;
                if(!IPAddress.TryParse(host,out address)) return false;
                if(address.IsIPv4MappedToIPv6) address=address.MapToIPv4();
                return IPAddress.IsLoopback(address);
            }
            string name=uri.Host;
            if(name.EndsWith(".",StringComparison.Ordinal)) name=name.Substring(0,name.Length-1);
            return string.Equals(name,"localhost",StringComparison.OrdinalIgnoreCase);
        }

        internal static string Endpoint(string baseUrl,string suffix) {
            Validate(baseUrl);
            if(suffix!="/chat/completions" && suffix!="/models")
                throw new InvalidOperationException("请求参数无效。");
            string root=baseUrl;
            while(root.Length>0 && root[root.Length-1]=='/') root=root.Substring(0,root.Length-1);
            return root+suffix;
        }

        internal static string BuildChatBody(string model,string prompt,byte[] jpeg) {
            CheckModel(model);
            CheckPrompt(prompt);
            if(jpeg!=null && jpeg.Length>MaxJpegBytes) throw new InvalidOperationException("请求内容过大。");
            var message=new Dictionary<string,object>();
            message["role"]="user";
            if(jpeg!=null && jpeg.Length>0) {
                var text=new Dictionary<string,object>();
                text["type"]="text";
                text["text"]=prompt;
                var image=new Dictionary<string,object>();
                image["type"]="image_url";
                var imageUrl=new Dictionary<string,object>();
                imageUrl["url"]="data:image/jpeg;base64,"+Convert.ToBase64String(jpeg);
                image["image_url"]=imageUrl;
                message["content"]=new object[]{text,image};
            } else {
                message["content"]=prompt;
            }
            var root=new Dictionary<string,object>();
            root["model"]=model;
            root["messages"]=new object[]{message};
            root["stream"]=false;
            try {
                return CreateSerializer().Serialize(root);
            } catch(Exception) {
                throw new ModelException("私有模型请求失败。");
            }
        }

        internal static string ParseChatResponse(string json) {
            if(string.IsNullOrEmpty(json)) throw new ModelException("私有模型响应无效。");
            object rootObj;
            try {
                rootObj=CreateSerializer().DeserializeObject(json);
            } catch(Exception) {
                throw new ModelException("私有模型响应无效。");
            }
            Dictionary<string,object> root=rootObj as Dictionary<string,object>;
            if(root==null) throw new ModelException("私有模型响应无效。");
            object choicesObj;
            if(!root.TryGetValue("choices",out choicesObj)) throw new ModelException("私有模型响应无效。");
            object[] choices=AsArray(choicesObj);
            if(choices==null || choices.Length==0) throw new ModelException("私有模型响应无效。");
            Dictionary<string,object> choice=choices[0] as Dictionary<string,object>;
            if(choice==null) throw new ModelException("私有模型响应无效。");
            object messageObj;
            if(!choice.TryGetValue("message",out messageObj)) throw new ModelException("私有模型响应无效。");
            Dictionary<string,object> message=messageObj as Dictionary<string,object>;
            if(message==null) throw new ModelException("私有模型响应无效。");
            object roleObj;
            if(message.TryGetValue("role",out roleObj) && roleObj!=null) {
                string role=roleObj as string;
                if(role==null || !string.Equals(role,"assistant",StringComparison.OrdinalIgnoreCase))
                    throw new ModelException("私有模型响应无效。");
            }
            object contentObj;
            if(!message.TryGetValue("content",out contentObj)) throw new ModelException("私有模型响应无效。");
            string content=contentObj as string;
            if(content!=null) {
                if(content.Length==0) throw new ModelException("私有模型响应无效。");
                return content;
            }
            object[] parts=AsArray(contentObj);
            if(parts!=null) {
                var builder=new StringBuilder();
                for(int i=0;i<parts.Length;i++) {
                    Dictionary<string,object> part=parts[i] as Dictionary<string,object>;
                    if(part==null) continue;
                    object typeObj;
                    if(part.TryGetValue("type",out typeObj)) {
                        string type=typeObj as string;
                        if(type==null || !string.Equals(type,"text",StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    object textObj;
                    if(!part.TryGetValue("text",out textObj)) continue;
                    string text=textObj as string;
                    if(text!=null) builder.Append(text);
                }
                if(builder.Length==0) throw new ModelException("私有模型响应无效。");
                return builder.ToString();
            }
            throw new ModelException("私有模型响应无效。");
        }

        internal static string[] ParseModelsResponse(string json) {
            if(string.IsNullOrEmpty(json)) throw new ModelException("私有模型响应无效。");
            object rootObj;
            try {
                rootObj=CreateSerializer().DeserializeObject(json);
            } catch(Exception) {
                throw new ModelException("私有模型响应无效。");
            }
            Dictionary<string,object> root=rootObj as Dictionary<string,object>;
            if(root==null) throw new ModelException("私有模型响应无效。");
            object dataObj;
            if(!root.TryGetValue("data",out dataObj)) throw new ModelException("私有模型响应无效。");
            object[] data=AsArray(dataObj);
            if(data==null) throw new ModelException("私有模型响应无效。");
            var ids=new List<string>();
            for(int i=0;i<data.Length;i++) {
                Dictionary<string,object> item=data[i] as Dictionary<string,object>;
                if(item==null) continue;
                object idObj;
                if(!item.TryGetValue("id",out idObj)) continue;
                string id=idObj as string;
                if(string.IsNullOrWhiteSpace(id) || id.Length>1024) continue;
                ids.Add(id);
            }
            return ids.ToArray();
        }

        internal static HttpWebRequest CreateRequest(string baseUrl,string method,string key,int timeoutSeconds) {
            Validate(baseUrl);
            CheckTimeout(timeoutSeconds);
            CheckKey(key);
            if(method!="GET" && method!="POST") throw new InvalidOperationException("请求参数无效。");
            string suffix=method=="GET" ? "/models" : "/chat/completions";
            Uri uri=new Uri(Endpoint(baseUrl,suffix),UriKind.Absolute);
            return CreateRequestCore(uri,method,key,timeoutSeconds);
        }

        static HttpWebRequest CreateRequestCore(Uri uri,string method,string key,int timeoutSeconds) {
            HttpWebRequest request=(HttpWebRequest)WebRequest.Create(uri);
            request.Method=method;
            request.Proxy=null;
            request.AllowAutoRedirect=false;
            request.Credentials=null;
            request.UseDefaultCredentials=false;
            request.PreAuthenticate=false;
            request.CookieContainer=null;
            request.KeepAlive=false;
            request.Pipelined=false;
            request.SendChunked=false;
            request.AutomaticDecompression=DecompressionMethods.None;
            request.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.Timeout=timeoutSeconds*1000;
            request.ReadWriteTimeout=timeoutSeconds*1000;
            request.MaximumResponseHeadersLength=32;
            request.Accept="application/json";
            request.UserAgent="ChengDun";
            request.Headers["Cache-Control"]="no-store";
            if(method=="POST") request.ContentType="application/json; charset=utf-8";
            if(!string.IsNullOrEmpty(key)) request.Headers["Authorization"]="Bearer "+key;
            try { request.ServicePoint.Expect100Continue=false; } catch(Exception) { }
            return request;
        }

        internal static string ServiceError(int status){
            switch(status){
                case 401:return "认证失败（401），请核对密钥。";
                case 403:return "访问被拒绝（403），请核对模型权限。";
                case 404:return "未找到接口或模型（404），请核对 /v1 路径和模型名。";
                case 408:case 504:return "服务器响应超时，请稍后重试。";
                case 413:return "请求过大（413），请调小缩略图。";
                case 429:return "请求受限（429），请稍后重试并检查服务额度。";
                case 400:case 422:return "请求格式不受支持，请检查模型名称和多模态能力。";
                default:return status>=300 && status<400?"未跟随重定向，请填写最终服务地址。":"私有模型服务返回错误。";
            }
        }

        static string Send(string baseUrl,string suffix,string method,string key,string body,int timeoutSeconds,CancellationToken token) {
            Uri uri=new Uri(Endpoint(baseUrl,suffix),UriKind.Absolute);
            HttpWebRequest request=CreateRequestCore(uri,method,key,timeoutSeconds);
            byte[] payload=null;
            if(body!=null) {
                payload=Encoding.UTF8.GetBytes(body);
                request.ContentLength=payload.Length;
            }
            int timeoutMs=timeoutSeconds*1000;
            using(var timeoutCts=new CancellationTokenSource()) {
                timeoutCts.CancelAfter(timeoutMs);
                using(var linked=CancellationTokenSource.CreateLinkedTokenSource(token,timeoutCts.Token)) {
                    try {
                        using(linked.Token.Register(delegate {
                            try { request.Abort(); } catch(Exception) { }
                        })) {
                            if(payload!=null) {
                                using(Stream stream=request.GetRequestStream()) {
                                    stream.Write(payload,0,payload.Length);
                                    stream.Flush();
                                }
                            }
                            using(HttpWebResponse response=(HttpWebResponse)request.GetResponse()) {
                                if(token.IsCancellationRequested) throw new OperationCanceledException();
                                if(timeoutCts.IsCancellationRequested) throw new ModelException("请求超时。");
                                int code=(int)response.StatusCode;
                                if(code<200 || code>=300)throw new ModelException(ServiceError(code));
                                if(!SameEndpoint(uri,response.ResponseUri)) throw new ModelException("私有模型服务返回错误。");
                                return ReadLimited(response,token,timeoutCts);
                            }
                        }
                    } catch(ModelException) {
                        throw;
                    } catch(OperationCanceledException) {
                        if(token.IsCancellationRequested) throw;
                        if(timeoutCts.IsCancellationRequested) throw new ModelException("请求超时。");
                        throw new OperationCanceledException();
                    } catch(WebException ex) {
                        HttpWebResponse errorResponse=ex.Response as HttpWebResponse;
                        int status=errorResponse==null?0:(int)errorResponse.StatusCode;
                        if(errorResponse!=null) {
                            try { errorResponse.Close(); } catch(Exception) { }
                        }
                        if(token.IsCancellationRequested) throw new OperationCanceledException();
                        if(timeoutCts.IsCancellationRequested || ex.Status==WebExceptionStatus.Timeout)
                            throw new ModelException("请求超时。");
                        if(errorResponse!=null)throw new ModelException(ServiceError(status));
                        if(ex.Status==WebExceptionStatus.TrustFailure || ex.Status==WebExceptionStatus.SecureChannelFailure)
                            throw new ModelException("安全连接失败，请核对服务器证书和主机名。");
                        throw new ModelException("无法连接私有模型服务。");
                    } catch(Exception) {
                        if(token.IsCancellationRequested) throw new OperationCanceledException();
                        if(timeoutCts.IsCancellationRequested) throw new ModelException("请求超时。");
                        throw new ModelException("私有模型请求失败。");
                    }
                }
            }
        }

        static string ReadLimited(HttpWebResponse response,CancellationToken token,CancellationTokenSource timeoutCts) {
            if(response.ContentLength>MaxResponseBytes) throw new ModelException("私有模型响应过大。");
            using(Stream stream=response.GetResponseStream()) {
                if(stream==null) throw new ModelException("私有模型响应无效。");
                byte[] buffer=new byte[8192];
                using(var memory=new MemoryStream()) {
                    int total=0;
                    while(true) {
                        if(token.IsCancellationRequested) throw new OperationCanceledException();
                        if(timeoutCts.IsCancellationRequested) throw new ModelException("请求超时。");
                        int read=stream.Read(buffer,0,buffer.Length);
                        if(read<=0) break;
                        total+=read;
                        if(total>MaxResponseBytes) throw new ModelException("私有模型响应过大。");
                        memory.Write(buffer,0,read);
                    }
                    if(token.IsCancellationRequested) throw new OperationCanceledException();
                    if(timeoutCts.IsCancellationRequested) throw new ModelException("请求超时。");
                    return Encoding.UTF8.GetString(memory.ToArray());
                }
            }
        }

        static bool SameEndpoint(Uri expected,Uri actual) {
            if(expected==null || actual==null || !actual.IsAbsoluteUri) return false;
            if(!string.Equals(expected.Scheme,actual.Scheme,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.Equals(expected.Host,actual.Host,StringComparison.OrdinalIgnoreCase)) return false;
            if(expected.Port!=actual.Port) return false;
            return string.Equals(expected.AbsolutePath,actual.AbsolutePath,StringComparison.Ordinal);
        }

        static void CheckTimeout(int timeoutSeconds) {
            if(timeoutSeconds<MinTimeoutSeconds || timeoutSeconds>MaxTimeoutSeconds)
                throw new InvalidOperationException("超时时间无效。");
        }

        static void CheckModel(string model) {
            if(string.IsNullOrWhiteSpace(model) || model.Length>MaxModelChars)
                throw new InvalidOperationException("请求参数无效。");
            for(int i=0;i<model.Length;i++) {
                if(char.IsControl(model[i])) throw new InvalidOperationException("请求参数无效。");
            }
        }

        static void CheckPrompt(string prompt) {
            if(string.IsNullOrWhiteSpace(prompt)) throw new InvalidOperationException("请求参数无效。");
            if(prompt.Length>MaxPromptChars) throw new InvalidOperationException("请求内容过大。");
        }

        static void CheckKey(string key) {
            if(key==null || key.Length==0) return;
            if(key.Length>MaxKeyChars || key.Trim().Length==0)
                throw new InvalidOperationException("请求参数无效。");
            for(int i=0;i<key.Length;i++) {
                char c=key[i];
                if(c<=0x20 || c>=0x7f) throw new InvalidOperationException("请求参数无效。");
            }
        }

        static JavaScriptSerializer CreateSerializer() {
            var serializer=new JavaScriptSerializer();
            serializer.MaxJsonLength=32*1024*1024;
            serializer.RecursionLimit=32;
            return serializer;
        }

        static object[] AsArray(object value) {
            object[] array=value as object[];
            if(array!=null) return array;
            ArrayList list=value as ArrayList;
            if(list!=null) return list.ToArray();
            return null;
        }
    }
}
