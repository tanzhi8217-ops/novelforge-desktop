using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace NovelForge {
    public static class TrainingDialog {
        public static void Show(Window parent,Library library,Book book,int chapter,string wish) {
            var data=new Training(library.Root,book);
            DockPanel root; StackPanel buttons;
            var window=Dialogs.Frame(parent,"文风与训练 · "+book.Title,840,660,out root,out buttons);
            var status=Dialogs.Label("");
            DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status);
            var stop=Dialogs.Button("停止任务",false); stop.Visibility=Visibility.Collapsed; buttons.Children.Add(stop);
            var close=Dialogs.Button("完成",true); close.IsCancel=true; buttons.Children.Add(close);
            var tabs=new TabControl();root.Children.Add(tabs);
            CancellationTokenSource job=null;
            stop.Click+=(s,e)=>{if(job!=null)job.Cancel();};
            window.Closing+=(s,e)=>{if(job!=null){e.Cancel=true;status.Text="任务正在运行。可点击「停止任务」。";}};

            var style=new StackPanel {Margin=new Thickness(12)};
            tabs.Items.Add(new TabItem {Header="文风库",Content=new ScrollViewer {Content=style,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
            var use=new CheckBox {Content="生成正文时参考本书的定稿样本",IsChecked=book.UseStyleExamples,Margin=new Thickness(0,6,0,4)};
            style.Children.Add(use);
            style.Children.Add(Dialogs.Label("最多选取三段相关范例。使用在线模型时，选中的片段会随写作请求发送。"));
            var row=new WrapPanel {Margin=new Thickness(0,8,0,10)}; style.Children.Add(row);
            var add=Dialogs.Button("收录当前章定稿",true);row.Children.Add(add);
            var import=Dialogs.Button("批量导入 TXT / Markdown",false);row.Children.Add(import);
            var remove=Dialogs.Button("移出所选样本",false);row.Children.Add(remove);
            var samples=new ListBox {Height=125};style.Children.Add(samples);
            var sampleText=Dialogs.Input("",true);sampleText.IsReadOnly=true;sampleText.Height=170;
            style.Children.Add(Dialogs.Label("样本文字"));style.Children.Add(sampleText);
            Action refreshSamples=()=>{
                samples.ItemsSource=data.Examples.AsEnumerable().Reverse().ToList(); samples.DisplayMemberPath="Source";
                if(samples.Items.Count>0)samples.SelectedIndex=0;
                else sampleText.Clear();
                status.Text="文风库已收录 "+data.Examples.Count+" 份样本";
            };
            samples.SelectionChanged+=(s,e)=>{var selected=samples.SelectedItem as StyleExample;sampleText.Text=selected==null?"":selected.Text;};
            Action<Exception> error=ex=>{status.Text=ex.Message;MessageBox.Show(window,ex.Message,"文风与训练");};
            use.Click+=(s,e)=>{
                bool old=book.UseStyleExamples;
                try{book.UseStyleExamples=use.IsChecked==true;library.Save(book);status.Text="文风设置已保存";}
                catch(Exception ex){book.UseStyleExamples=old;use.IsChecked=old;error(ex);}
            };
            add.Click+=(s,e)=>{
                try {
                    var c=book.Chapters[chapter];
                    if(string.IsNullOrWhiteSpace(c.Text)||c.Text.Trim().Length<20)throw new ArgumentException("当前章还没有可收录的正文，至少需要 20 个字符。");
                    int count=data.Record(new[]{new StyleExample {Source="本书第 "+(chapter+1)+" 章",
                        Text=c.Text,Instruction=string.IsNullOrWhiteSpace(c.Plan)?"按定稿文风描写「"+c.Title+"」。":c.Plan}});
                    refreshSamples();status.Text=count==0?"这一稿已收录。":"本章定稿已收录。重复收录本章会更新该样本。";
                }catch(Exception ex){error(ex);}
            };
            import.Click+=(s,e)=>{
                try {
                    var file=new OpenFileDialog {Multiselect=true,Filter="小说样本 (*.txt;*.md)|*.txt;*.md"};
                    if(file.ShowDialog(window)!=true)return;
                    var entries=file.FileNames.Select(path=>{
                        if(new FileInfo(path).Length>700000)throw new InvalidDataException("请先按章节拆分："+Path.GetFileName(path));
                        return new StyleExample {Source="导入 · "+Path.GetFileName(path),Text=File.ReadAllText(path,new UTF8Encoding(false,true)),
                            Instruction="写一段符合这份定稿文风的中文小说。"};
                    }).ToList();
                    int count=data.Record(entries);refreshSamples();status.Text="已新增或更新 "+count+" 份样本。";
                }catch(Exception ex){error(ex);}
            };
            remove.Click+=(s,e)=>{
                var item=samples.SelectedItem as StyleExample;if(item==null)return;
                if(MessageBox.Show(window,"把所选样本移出文风库？原稿和已训练版本会保留。","移出样本",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                try{data.Remove(item);refreshSamples();}catch(Exception ex){error(ex);}
            };
            refreshSamples();

            var train=new StackPanel {Margin=new Thickness(12)};
            tabs.Items.Add(new TabItem {Header="模型训练与版本",Content=new ScrollViewer {Content=train,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
            string runtimeState;
            try{data.Runtime();runtimeState="本地 Qwen2.5 0.5B 已就绪 · 用 CPU 做 LoRA 微调";}
            catch(InvalidOperationException ex){runtimeState=ex.Message;}
            train.Children.Add(Dialogs.Label(runtimeState));
            train.Children.Add(Dialogs.Label("训练使用本书文风库中的定稿。每轮生成独立版本，可从基础模型开始，也可接续所选版本。"));
            var versionName=Dialogs.Input("文风 "+DateTime.Now.ToString("MM-dd HH:mm"),false);
            train.Children.Add(Dialogs.Label("新版本名称"));train.Children.Add(versionName);
            var settings=new WrapPanel {Margin=new Thickness(0,9,0,0)};
            train.Children.Add(settings);settings.Children.Add(Dialogs.Label("训练步数"));
            var steps=Dialogs.Input("12",false);steps.Width=65;steps.Margin=new Thickness(7,0,12,0);settings.Children.Add(steps);
            var resume=new CheckBox {Content="在所选版本上继续训练",VerticalAlignment=VerticalAlignment.Center};settings.Children.Add(resume);
            var start=Dialogs.Button("训练新版本",true);settings.Children.Add(start);
            train.Children.Add(Dialogs.Label("模型版本"));var versions=new ComboBox {MinHeight=30};train.Children.Add(versions);
            var info=Dialogs.Label(""); train.Children.Add(info);
            var activeLabel=Dialogs.Label("");train.Children.Add(activeLabel);
            var actions=new WrapPanel {Margin=new Thickness(0,5,0,0)};train.Children.Add(actions);
            var activate=Dialogs.Button("用所选版本写作",true);actions.Children.Add(activate);
            var compare=Dialogs.Button("与基础模型对照试写",false);actions.Children.Add(compare);
            var baseline=Dialogs.Button("用本地基础模型",false);actions.Children.Add(baseline);
            var original=Dialogs.Button("恢复原来的写作模型",false);actions.Children.Add(original);
            var requests=Dialogs.Input(string.IsNullOrWhiteSpace(wish)?"用中文写一小段小说开头，雨夜有人敲门。":wish,false);
            train.Children.Add(Dialogs.Label("对照试写题目"));train.Children.Add(requests);
            Action updateDetails=()=>{
                var selected=versions.SelectedItem as TrainingVersion;
                info.Text=selected==null?"尚无训练版本":string.Format("样本 {0} 份 · 训练 {1} 步 · 末步 loss {2:F3} · 更新 {3:N0} 个权重",selected.Samples,selected.Steps,selected.LastLoss,selected.ChangedWeights)
                    +(selected.ValidationBefore.HasValue&&selected.ValidationAfter.HasValue
                        ? string.Format("\n留出样本 loss：{0:F3} → {1:F3}",selected.ValidationBefore.Value,selected.ValidationAfter.Value)
                        : "\n收录五份及以上定稿时，可显示留出样本 loss。");
                activeLabel.Text="本书当前写作模型："+(string.IsNullOrEmpty(book.LocalModel)?"模型设置中的服务":book.LocalModel=="base"?"本地基础模型":
                    data.Versions().Where(v=>v.Id==book.LocalModel).Select(v=>v.Name).FirstOrDefault()??"版本已缺失");
            };
            versions.SelectionChanged+=(s,e)=>updateDetails();
            Action<string> refreshVersions=id=>{
                var all=data.Versions();versions.ItemsSource=all;
                versions.SelectedItem=all.FirstOrDefault(v=>v.Id==id)??all.FirstOrDefault();updateDetails();
            };
            Action<string> setMode=id=>{
                string old=book.LocalModel;
                try{book.LocalModel=id;library.Save(book);updateDetails();status.Text="已更新本书的写作模型。";}
                catch(Exception ex){book.LocalModel=old;error(ex);}
            };
            activate.Click+=(s,e)=>{var selected=versions.SelectedItem as TrainingVersion;if(selected!=null)setMode(selected.Id);else status.Text="请先训练一个版本。";};
            baseline.Click+=(s,e)=>{try{data.Runtime();setMode("base");}catch(Exception ex){error(ex);}};
            original.Click+=(s,e)=>setMode(null);
            refreshVersions(book.LocalModel);

            Func<Func<IProgress<string>,CancellationToken,Task>,Task> run=async work=>{
                if(job!=null)return;
                using(var current=new CancellationTokenSource()) {
                    job=current;tabs.IsEnabled=false;close.IsEnabled=false; stop.Visibility=Visibility.Visible;
                    try{await work(new Progress<string>(s=>status.Text=s),current.Token);}
                    catch(OperationCanceledException){status.Text="已停止任务。";}
                    catch(Exception ex){error(ex);}
                    finally{job=null;tabs.IsEnabled=true;close.IsEnabled=true;stop.Visibility=Visibility.Collapsed;}
                }
            };
            start.Click+=async(s,e)=>await run(async (progress,token)=>{
                int n;
                if(!int.TryParse(steps.Text,out n)||n<1||n>200)throw new ArgumentException("训练步数请填 1 到 200。");
                if(string.IsNullOrWhiteSpace(versionName.Text))throw new ArgumentException("请填写新版本名称。");
                var selected=versions.SelectedItem as TrainingVersion;
                if(resume.IsChecked==true && selected==null)throw new ArgumentException("请选择要接续的版本。");
                status.Text="正在初始化训练…";
                var result=await data.Train(versionName.Text.Trim(),n,resume.IsChecked==true?selected.Id:null,progress,token);
                refreshVersions(result.Id);status.Text="已保存新版本。可以先试写比较，再启用。";
            });
            compare.Click+=async(s,e)=>await run(async(progress,token)=>{
                var selected=versions.SelectedItem as TrainingVersion;
                if(selected==null)throw new ArgumentException("请先训练一个版本。");
                if(string.IsNullOrWhiteSpace(requests.Text))throw new ArgumentException("请输入同一个试写题目。");
                var result=await data.Generate(selected.Id,requests.Text,true,96,progress,token);
                status.Text="基础模型与「"+selected.Name+"」已完成对照试写。";
                ShowComparison(window,selected,result);
            });
            window.ShowDialog();
        }

        static void ShowComparison(Window owner,TrainingVersion version,LocalReply result) {
            DockPanel root;StackPanel buttons;var window=Dialogs.Frame(owner,"同题试写 · "+version.Name,920,540,out root,out buttons);
            var close=Dialogs.Button("完成",true);close.IsCancel=true;buttons.Children.Add(close);
            var note=Dialogs.Label("同一个题目、相同解码设置，左侧为基础模型，右侧为所选训练版本。");
            DockPanel.SetDock(note,Dock.Top);root.Children.Add(note);
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());root.Children.Add(grid);
            for(int i=0;i<2;i++){
                var pane=new DockPanel {Margin=new Thickness(5)};
                Grid.SetColumn(pane,i);grid.Children.Add(pane);
                var label=Dialogs.Label(i==0?"基础模型":version.Name);DockPanel.SetDock(label,Dock.Top);pane.Children.Add(label);
                var text=Dialogs.Input(i==0?result.Baseline:result.Text,true);text.IsReadOnly=true;pane.Children.Add(text);
            }
            window.ShowDialog();
        }
    }
}
