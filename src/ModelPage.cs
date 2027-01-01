using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ChengDun {
    internal sealed class ModelProfile {
        public string Url,Model,Key;
        public int Timeout,Edge;
        internal void Validate(bool model){
            PrivateModel.Validate(Url);
            if(Timeout<5 || Timeout>120 || !new[]{256,512,768}.Contains(Edge) ||
               (model && string.IsNullOrWhiteSpace(Model)) || Model.Length>200 || Model.Any(char.IsControl) ||
               Key==null || Key.Length>PrivateModel.MaxKeyChars || Key.Any(c=>c<=0x20 || c>=0x7f))throw new ArgumentException();
        }
    }
    public sealed partial class Shell {
        CancellationTokenSource currentJob;
        ModelProfile automatic;
        void Job(string text){if(!disposed)Set("JobState",text);}
        ModelProfile FormProfile(bool model=true){
            var p=new ModelProfile{Url=Get<TextBox>("ModelUrl").Text.Trim(),Key=Get<PasswordBox>("ModelKey").Password,
                Model=Get<ComboBox>("ModelId").Text.Trim(),Edge=(int)Get<ComboBox>("ModelEdge").SelectedItem};
            try{
                if(!int.TryParse(Get<TextBox>("ModelTimeout").Text,out p.Timeout))throw new ArgumentException();
                p.Validate(model);
                return p;
            }catch{Job("请核对以 /v1 结尾的 HTTPS 地址、密钥、模型名和 5 至 120 秒的超时设置。仅回环允许 HTTP。");return null;}
        }
        void LoadModel(){
            try{
                var p=insightFiles.Read<ModelProfile>("model");
                if(p==null)return;
                p.Validate(true);
                Get<TextBox>("ModelUrl").Text=p.Url;
                Get<PasswordBox>("ModelKey").Password=p.Key;
                Get<ComboBox>("ModelId").Text=p.Model;
                Get<TextBox>("ModelTimeout").Text=p.Timeout.ToString();
                Get<ComboBox>("ModelEdge").SelectedItem=p.Edge;
                Job("已加载加密配置，尚未请求模型。");
            }catch{Job("无法读取模型配置。可删除后重新填写。");}
        }
        void BindModel(){
            var edge=Get<ComboBox>("ModelEdge");
            edge.ItemsSource=new[]{256,512,768};edge.SelectedIndex=1;
            var auto=Get<CheckBox>("AutoExplain");
            Get<TextBox>("ModelUrl").TextChanged+=(s,e)=>{
                Get<PasswordBox>("ModelKey").Clear();auto.IsChecked=false;OffFolder();
                Get<ComboBox>("ModelId").ItemsSource=null;
            };
            Get<PasswordBox>("ModelKey").PasswordChanged+=(s,e)=>{auto.IsChecked=false;OffFolder();};
            Get<ComboBox>("ModelId").AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((s,e)=>{auto.IsChecked=false;OffFolder();}));
            Click("StopJob",()=>{if(currentJob!=null){currentJob.Cancel();Job("正在取消，已经送达的请求无法撤回。");}});
            Click("SaveModel",()=>{
                var profile=FormProfile();if(profile==null)return;
                try{insightFiles.Write("model",profile);Job("已使用当前账户加密保存，未发出网络请求。");}
                catch{Job("无法保存模型配置。");}
            });
            Click("EraseModel",()=>{
                if(!Confirm("删除模型配置","删除本机模型配置及密钥，关闭自动解读。"))return;
                OffFolder();
                auto.IsChecked=false;
                Get<TextBox>("ModelUrl").Clear();Get<ComboBox>("ModelId").Text="";Get<PasswordBox>("ModelKey").Clear();
                try{insightFiles.Delete("model");Job("已删除本机模型配置。");}catch{Job("配置删除失败，请检查文件权限。");}
            });
            Click("GetModels",()=>{
                var p=FormProfile(false);if(p==null)return;
                RunJob("获取模型列表",async token=>{
                    insightFiles.Audit("models");
                    var list=await Task.Run(()=>PrivateModel.Models(p.Url,p.Key,p.Timeout,token));
                    token.ThrowIfCancellationRequested();if(disposed)return;
                    auto.IsChecked=false;OffFolder();
                    ApplyModelList(Get<ComboBox>("ModelId"),list,p.Model);
                    Job("已取得 "+list.Length+" 个模型，可直接输入其他名称。");
                });
            });
            Click("TryModel",()=>TestModel(false));
            Click("TestVision",()=>TestModel(true));
            Click("ExplainDay",()=>Explain(false));
            auto.Checked+=(s,e)=>{
                var profile=FormProfile();
                if(profile==null || !Confirm("本次会话自动解读","出现优先提醒后向 "+profile.Url+" 发送当日采样时段和计数，不发送图片、文件名、应用名或地址。每十分钟最多一次，退出失效。")){
                    auto.IsChecked=false;return;
                }
                wantExplanation=false;automatic=profile;
            };
            auto.Unchecked+=(s,e)=>{automatic=null;wantExplanation=false;};
        }
        async void RunJob(string title,Func<CancellationToken,Task> work) {
            if(currentJob!=null){Job("已有任务运行，请等待或取消。");return;}
            string[] buttons={"SaveModel","GetModels","TryModel","TestVision","EraseModel","Classify","PickCatalog","ClearCatalog","Correct","ExplainApp","ExplainDay","ModelId","ModelUrl","ModelKey","ModelEdge","ModelTimeout","AutoExplain","EraseDays","FolderAi"};
            currentJob=new CancellationTokenSource();
            foreach(var name in buttons)Get<Control>(name).IsEnabled=false;
            Enable("StopJob",true);Enable("Rescan",false);Job(title+"…");
            try{await work(currentJob.Token);}
            catch(OperationCanceledException){Job("任务已取消。已送达的请求无法撤回。");}
            catch(PrivateModel.ModelException ex){Job(title+"未完成。"+ex.Message);}
            catch(InvalidDataException){Job("目录分析响应格式无效。请检查模型能否按要求返回分类数组。");}
            catch(UnauthorizedAccessException){Job("本地访问被拒绝。请核对目录和存储权限。");}
            catch(IOException){Job("本地读写失败。请检查目录、审计存储和文件占用。");}
            catch(Exception){Job(currentJob.IsCancellationRequested?"任务已取消。":title+"未完成。请检查目录权限、审计存储、地址、证书、密钥和模型能力。");}
            finally{
                currentJob.Dispose();currentJob=null;
                if(!disposed){
                    foreach(var name in buttons)Get<Control>(name).IsEnabled=true;
                    Enable("StopJob",false);Enable("Rescan",mapRoot!=null);RefreshIntelligence();
                }
            }
        }
        internal static byte[] DemoImage(){
            using(var image=new System.Drawing.Bitmap(96,96))
            using(var g=System.Drawing.Graphics.FromImage(image))
            using(var bytes=new MemoryStream()){
                g.Clear(System.Drawing.Color.White);g.FillRectangle(System.Drawing.Brushes.Blue,16,16,64,64);
                image.Save(bytes,System.Drawing.Imaging.ImageFormat.Jpeg);return bytes.ToArray();
            }
        }
        internal static void ApplyModelList(ComboBox box,string[] models,string current){
            box.ItemsSource=models;
            box.SelectedIndex=string.IsNullOrEmpty(current)?(models.Length==0?-1:0):Array.IndexOf(models,current);
            if(box.SelectedIndex<0)box.Text=current??"";
        }
        internal static bool IsBlue(string response){
            string color=(response??"").Trim().TrimEnd('。','.', '！','!').Trim();
            return color=="蓝" || color=="蓝色" || string.Equals(color,"blue",StringComparison.OrdinalIgnoreCase);
        }
        void TestModel(bool vision){
            var p=FormProfile();if(p==null)return;
            RunJob(vision?"测试多模态":"测试文本",async token=>{
                insightFiles.Audit(vision?"test-image":"test-text");
                var response=await Task.Run(()=>PrivateModel.Ask(p.Url,p.Model,p.Key,vision?"图片中心是什么颜色？只回答中文颜色。":"请只回答 OK",vision?DemoImage():null,p.Timeout,token));
                token.ThrowIfCancellationRequested();
                bool ok=vision?IsBlue(response):response.Trim().Equals("OK",StringComparison.OrdinalIgnoreCase);
                Job(ok?"模型正确回答了固定测试样本。":"已收到响应，但答案与样本不符。请复核模型能力。");
            });
        }
        void Explain(bool auto) {
            var p=auto?automatic:FormProfile();if(p==null)return;
            var day=auto?insights.Day(DateTime.Now):insights.Days.FirstOrDefault(d=>d.Date==Get<ComboBox>("DayPick").SelectedItem as string);
            if(day==null || day.Samples==0){Job("缺少有效采样，请在运行监测后重试。");return;}
            string facts=DayPromptFacts(day);
            int rounds=day.Samples;
            if(!auto && !Confirm("发送当日汇总","将以下采样时段和计数发往 "+p.Url+" 供模型解读。没有文件或应用名称。\n\n"+facts))return;
            RunJob("解读日报",async token=>{
                insightFiles.Audit(auto?"explain-auto":"explain-day");
                string prompt="只根据以下不完整监测计数写简短中文摘要和核对建议。无法判断全天安全。读取与发送时间相关不能证明泄漏。不要给出命令、网址或操作授权。"+facts;
                var answer=await Task.Run(()=>PrivateModel.Ask(p.Url,p.Model,p.Key,prompt,null,p.Timeout,token));
                token.ThrowIfCancellationRequested();if(disposed)return;
                day.AdviceSamples=rounds;
                SetDayAdvice(day,new string(answer.Where(c=>!char.IsControl(c)||c=='\n').Take(1200).ToArray()));
                Job("解读已更新。模型没有系统操作权限。");
            });
        }
    }
}
