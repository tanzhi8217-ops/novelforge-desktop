using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;

namespace NovelForge {
    public sealed class ProjectBoard {
        readonly Library library;
        readonly Book book;
        readonly int current;
        readonly Func<string,int,IProgress<string>,CancellationToken,Task<string>> generate;
        readonly Window window;
        readonly TabControl tabs=new TabControl {TabStripPlacement=Dock.Left,BorderThickness=new Thickness(0)};
        readonly TextBlock status=Dialogs.Label("");
        readonly TextBox title,genre,target,premise,world,cast,outline,timeline,threads,planCount,focus,batchDraft;
        readonly TextBlock range;
        readonly Button close,stop,write;
        CancellationTokenSource job;
        int? selected;
        int draftStart=-1;
        int draftCount;

        public static int? Show(Window owner,Library library,Book book,int current,
            Func<string,int,IProgress<string>,CancellationToken,Task<string>> generate) {
            var board=new ProjectBoard(owner,library,book,current,generate);
            board.window.ShowDialog(); return board.selected;
        }

        ProjectBoard(Window owner,Library library,Book book,int current,
            Func<string,int,IProgress<string>,CancellationToken,Task<string>> generate) {
            this.library=library;this.book=book;this.current=current;this.generate=generate;
            DockPanel root;StackPanel buttons;
            window=Dialogs.Frame(owner,"创作导航 · "+book.Title,960,735,out root,out buttons);
            window.MinWidth=675;window.MinHeight=475;
            var heading=new TextBlock {Text=book.Title,FontSize=24,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,0,12),
                TextTrimming=TextTrimming.CharacterEllipsis};
            DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
            status.Foreground=(Brush)new BrushConverter().ConvertFromString("#426657");
            DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);root.Children.Add(tabs);
            stop=Dialogs.Button("停止生成",false);stop.Visibility=Visibility.Collapsed;buttons.Children.Add(stop);
            close=Dialogs.Button("保存并关闭",false);buttons.Children.Add(close);
            write=Dialogs.Button("进入正文",true);buttons.Children.Add(write);
            close.Click+=(s,e)=>window.Close();
            stop.Click+=(s,e)=>{if(job!=null)job.Cancel();};
            write.Click+=(s,e)=>{selected=book.Current;window.Close();};
            window.Closing+=(s,e)=>{
                if(job!=null){e.Cancel=true;status.Text="可以先停止正在进行的生成。";return;}
                try {SaveProject();}
                catch(Exception ex){selected=null;e.Cancel=true;status.Text=ex.Message;}
            };

            var start=Page("立项","故事从哪里开始？");
            title=Field(start,"书名",book.Title,0);
            genre=Field(start,"题材",book.Genre,0);
            target=Field(start,"预计总章数（可留空）",book.TargetChapters>0?book.TargetChapters.ToString():"",0);
            premise=Field(start,"故事创意与写作约定",book.Premise,170);
            var toSetting=AddButton(start,"下一步：设定与人物",true);
            toSetting.Click+=(s,e)=>tabs.SelectedIndex=1;

            var setting=Page("设定与人物","明确故事规则和人物动机");
            var genWorld=AddButton(setting,"AI 拟世界设定",true);
            world=Field(setting,"世界设定",book.World,138);
            var genCast=AddButton(setting,"AI 拟人物档案",true);
            cast=Field(setting,"人物档案",book.Cast,138);
            var toOutline=AddButton(setting,"下一步：全书大纲",false);
            toOutline.Click+=(s,e)=>tabs.SelectedIndex=2;

            var story=Page("全书大纲","从开端规划到结局");
            var genOutline=AddButton(story,"AI 拟全书大纲",true);
            outline=Field(story,"全书大纲",book.Outline,168);
            timeline=Field(story,"作者确认的时间线",book.Timeline,90);
            threads=Field(story,"伏笔与预计回收",book.Threads,90);

            var chapter=Page("分章细纲","把大纲拆成可写的章节");
            range=Dialogs.Label("");chapter.Children.Add(range);
            planCount=Field(chapter,"本批章数（1–6）","3",0);planCount.MaxLength=1;
            focus=Field(chapter,"这批章节特别要写什么（可留空）","",0);
            var genBatch=AddButton(chapter,"AI 拟本批细纲",true);
            batchDraft=Field(chapter,"审阅本批细纲","",190);
            batchDraft.ToolTip="也可粘贴自己写的细纲。每章以「## 第1章 章名」格式开头，编号按当前范围连续排列。";
            var accept=AddButton(chapter,"采纳并创建章节",true);
            chapter.Children.Add(Dialogs.Label("采纳前可以改标题和内容。已有正文或细纲的章节会保留。"));
            genWorld.Click+=async(s,e)=>await GenerateField(ActionKind.World,world,"世界设定");
            genCast.Click+=async(s,e)=>await GenerateField(ActionKind.Cast,cast,"人物档案");
            genOutline.Click+=async(s,e)=>await GenerateField(ActionKind.Outline,outline,"全书大纲");
            genBatch.Click+=async(s,e)=>await Run(async(progress,token)=>{
                SaveProject();
                if(string.IsNullOrWhiteSpace(book.Outline)&&string.IsNullOrWhiteSpace(book.Premise))
                    throw new ArgumentException("请先在立项填一句故事创意，或保存全书大纲。");
                int count=Count();int next=Planning.NextIndex(book);
                string result=await generate(Planning.BatchPrompt(book,count,focus.Text),1152,progress,token);
                token.ThrowIfCancellationRequested();batchDraft.Text=result;draftStart=next;draftCount=count;
                status.Text="细纲已生成，改好后点「采纳并创建章节」。";
            });
            accept.Click+=(s,e)=>{
                try {
                    SaveProject();int count=Count();int next=Planning.NextIndex(book);
                    if(draftStart>=0&&(draftStart!=next||draftCount!=count))
                        throw new InvalidOperationException("拟稿范围已变化，请恢复原章数或重新生成。");
                    if(book.TargetChapters>0&&next+count>book.TargetChapters)
                        throw new InvalidOperationException("采纳后将超过预计总章数，请调整章数。");
                    selected=Planning.SaveBatch(library,book,next,batchDraft.Text,count);
                    batchDraft.Clear();draftStart=-1;
                    ShowRange();status.Text="已保存第 "+(next+1)+" 至 "+(next+count)+" 章细纲。";
                }catch(Exception ex){status.Text=ex.Message;}
            };
            ShowRange();
        }

        StackPanel Page(string label,string heading) {
            var panel=new StackPanel {Margin=new Thickness(18,0,12,10)};
            var item=new TabItem {Header=label,Padding=new Thickness(12,12,12,12),
                Content=new ScrollViewer {Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
            tabs.Items.Add(item);
            panel.Children.Add(new TextBlock {Text=heading,FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,2,0,9)});
            return panel;
        }
        static TextBox Field(Panel parent,string label,string value,int height) {
            parent.Children.Add(Dialogs.Label(label));
            var editor=Dialogs.Input(value,height>0);if(height>0)editor.Height=height;
            parent.Children.Add(editor);return editor;
        }
        static Button AddButton(Panel parent,string label,bool primary) {
            var button=Dialogs.Button(label,primary);button.HorizontalAlignment=HorizontalAlignment.Left;
            button.Margin=new Thickness(0,10,0,3);parent.Children.Add(button);return button;
        }
        void ShowRange() {range.Text="下一批从第 "+(Planning.NextIndex(book)+1)+" 章开始。";}
        int Count() {
            int count;
            if(!int.TryParse(planCount.Text,out count)||count<1||count>Planning.BatchLimit)
                throw new ArgumentException("本批章数请填 1 到 6。");
            return count;
        }
        void SaveProject() {
            int desired=0;
            if(!string.IsNullOrWhiteSpace(target.Text)&&(!int.TryParse(target.Text,out desired)||desired<1||desired>10000))
                throw new ArgumentException("预计总章数填写 1 到 10000，或者留空。");
            string name=title.Text.Trim();
            if(name.Length==0)throw new ArgumentException("请填写书名。");
            var old=new[]{book.Title,book.Genre,book.Premise,book.World,book.Cast,book.Outline,book.Timeline,book.Threads};
            int before=book.TargetChapters;
            if(before==desired && Same(book.Title,name) && Same(book.Genre,genre.Text) &&
               Same(book.Premise,premise.Text) && Same(book.World,world.Text) && Same(book.Cast,cast.Text) &&
               Same(book.Outline,outline.Text) && Same(book.Timeline,timeline.Text) && Same(book.Threads,threads.Text))return;
            book.Title=name;book.Genre=genre.Text;book.TargetChapters=desired;book.Premise=premise.Text;
            book.World=world.Text;book.Cast=cast.Text;book.Outline=outline.Text;book.Timeline=timeline.Text;book.Threads=threads.Text;
            try{library.Save(book);}
            catch{
                book.Title=old[0];book.Genre=old[1];book.Premise=old[2];book.World=old[3];book.Cast=old[4];
                book.Outline=old[5];book.Timeline=old[6];book.Threads=old[7];book.TargetChapters=before;throw;
            }
        }
        static bool Same(string first,string second) {return (first??"")== (second??"");}
        Task GenerateField(ActionKind kind,TextBox editor,string name) {
            return Run(async (progress,token)=>{
                SaveProject();
                if(string.IsNullOrWhiteSpace(book.Premise))throw new ArgumentException("请在立项填写一句故事创意。");
                string text=await generate(Writing.Prompt(book,current,kind,""),1050,progress,token);
                token.ThrowIfCancellationRequested();
                string accepted=Dialogs.Review(window,"审阅 AI 建议 · "+name,text,name,false);
                if(accepted==null){status.Text="未采用这份建议。";return;}
                editor.Text=accepted;SaveProject();status.Text=name+"已保存。";
            });
        }
        async Task Run(Func<IProgress<string>,CancellationToken,Task> action) {
            if(job!=null)return;
            using(var active=new CancellationTokenSource()) {
                job=active;tabs.IsEnabled=false;close.IsEnabled=false;write.IsEnabled=false;
                stop.Visibility=Visibility.Visible;status.Text="正在请求模型…";
                try{await action(new Progress<string>(s=>status.Text=s),active.Token);}
                catch(OperationCanceledException){status.Text="生成已停止。";}
                catch(Exception ex){status.Text=ex.Message;}
                finally{job=null;tabs.IsEnabled=true;close.IsEnabled=true;write.IsEnabled=true;stop.Visibility=Visibility.Collapsed;}
            }
        }
    }
}
