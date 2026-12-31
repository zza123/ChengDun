using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace ChengDun {
    public sealed partial class Shell {
        // Remote inputs for folder review are allowlisted labels and counts only.
        static string HintFor(PrivacyItem item) {
            return kinds.Contains(item.Kind)?item.Kind:"待核对";
        }
        internal static string FolderFacts(IEnumerable<Candidate[]> groups) {
            return InsightFiles.Json(groups.Select((group,i)=>new {
                id=i,types=group.GroupBy(x=>HintFor(x.Source)).ToDictionary(g=>g.Key,g=>g.Count())
            }).ToArray());
        }
        internal static string[] FolderLabels(string answer,int expected){
            if(answer.Length>4096)throw new InvalidDataException();
            var values=new JavaScriptSerializer{RecursionLimit=4,MaxJsonLength=4096}.Deserialize<string[]>(answer);
            if(values==null || values.Length!=expected || values.Any(x=>x==null))throw new InvalidDataException();
            return values.Select(ImageLabel).ToArray();
        }
        string folderScope;
        ModelProfile folderProfile;
        string previousFacts;
        void OffFolder(){
            folderScope=null;folderProfile=null;previousFacts=null;
            Get<CheckBox>("FolderAi").IsChecked=false;
        }
        void BindFolder(){
            var toggle=Get<CheckBox>("FolderAi");
            toggle.Unchecked+=(s,e)=>{OffFolder();};
            toggle.Checked+=(s,e)=>{
                var profile=FormProfile();
                if(profile==null || currentJob!=null || mapRoot==null ||
                   !Confirm("授权本次目录分类",mapRoot+"\n\n本次会话向 "+profile.Url+" 发送该目录下按文件数量排序的前 30 个文件夹的匿名编号、类型和命中类别计数。立即分析并在复查变化后更新。不会发送文件名、路径、照片或文档内容。")){
                    toggle.IsChecked=false;
                    if(mapRoot==null)Job("请先选择目录扫描。");
                    return;
                }
                folderScope=mapRoot;folderProfile=profile;
                RunJob("AI 目录分类",ReviewFolders);
            };
        }
        async Task ReviewFolders(CancellationToken token) {
            var profile=folderProfile;
            if(profile==null || folderScope!=mapRoot || locked || map.Length==0)return;
            var groups=map.GroupBy(x=>Path.GetDirectoryName(x.Source.Path),StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g=>g.Count()).Take(30).Select(g=>g.ToArray()).ToArray();
            string facts=FolderFacts(groups);
            if(facts==previousFacts && groups.All(g=>g.All(c=>c.FolderLabel!=null)))return;
            insightFiles.Audit("classify-folders");
            string prompt="按匿名目录中的文件类型和线索计数推测每个目录的隐私类型。仅输出一个 JSON 字符串数组，严格按 id 顺序，长度 "+
                groups.Length+"。每项只能选："+string.Join("、",kinds)+"。不确定用待核对。数据 "+facts;
            Job("正在根据匿名统计推测目录类别…");
            var answer=await Task.Run(()=>PrivateModel.Ask(profile.Url,profile.Model,profile.Key,prompt,null,profile.Timeout,token));
            token.ThrowIfCancellationRequested();
            if(disposed || profile!=folderProfile)return;
            foreach(var row in map)row.FolderLabel=null;
            var labels=FolderLabels(answer,groups.Length);
            for(int i=0;i<groups.Length;i++)foreach(var row in groups[i])row.FolderLabel=labels[i];
            previousFacts=facts;ShowMap();
            Job("已分析 "+groups.Length+" 个目录。目录建议仅依据匿名统计，不表示已识别每个文件。");
        }

        bool ApproveBatch(ModelProfile profile,Candidate[] chosen,List<byte[]> previews){
            var layout=new DockPanel{Margin=new Thickness(18)};
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
            var cancel=new Button{Content="取消",IsCancel=true,IsDefault=true};
            var send=new Button{Content="仅发送本批 "+chosen.Length+" 张",Margin=new Thickness(8,0,0,0)};
            actions.Children.Add(cancel);actions.Children.Add(send);DockPanel.SetDock(actions,Dock.Bottom);layout.Children.Add(actions);
            var header=new TextBlock{Text="目标　"+profile.Url+"\n模型　"+profile.Model+"\n仅提交下列缩略图。画面可能包含隐私，请确认服务可信并核对留存策略。不会附带文件名和路径。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)};
            DockPanel.SetDock(header,Dock.Top);layout.Children.Add(header);
            var list=new StackPanel();
            for(int i=0;i<chosen.Length;i++){
                var picture=new BitmapImage();
                using(var stream=new MemoryStream(previews[i])){
                    picture.BeginInit();picture.CacheOption=BitmapCacheOption.OnLoad;picture.StreamSource=stream;picture.EndInit();picture.Freeze();
                }
                var item=new DockPanel{Margin=new Thickness(0,5,10,5)};
                item.Children.Add(new Image{Source=picture,Height=84,Width=118,Margin=new Thickness(0,0,10,0)});
                item.Children.Add(new TextBlock{Text=chosen[i].Source.Path,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
                list.Children.Add(item);
            }
            layout.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var dialog=new Window{Owner=Window,Title="澄盾 · 核对实际发送的图片",Content=layout,
                Width=Math.Min(660,SystemParameters.WorkArea.Width-24),Height=Math.Min(550,SystemParameters.WorkArea.Height-24),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
            send.Click+=(s,e)=>dialog.DialogResult=true;
            cancel.Click+=(s,e)=>dialog.DialogResult=false;
            return dialog.ShowDialog()==true;
        }
    }
}
