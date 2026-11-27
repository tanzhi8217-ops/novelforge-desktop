using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NovelForge {
    public static class Dialogs {
        static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        internal static Window Frame(Window parent,string title,int width,int height,out DockPanel root,out StackPanel buttons) {
            var win=new Window {Title=title,Owner=parent,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=width,Height=height,MinWidth=Math.Min(width,430),MinHeight=Math.Min(height,300),ShowInTaskbar=false,
                FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14,Background=Color("#FBFAF6"),Foreground=Color("#233F33")};
            root=new DockPanel {Margin=new Thickness(20)}; win.Content=root;
            buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
            DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
            return win;
        }
        internal static Button Button(string text,bool ok) { return new Button {Content=text,Padding=new Thickness(16,8,16,8),Margin=new Thickness(4,0,0,0),
            Background=Color(ok?"#245744":"#E9EEE6"),Foreground=ok?Brushes.White:Color("#244639"),BorderThickness=new Thickness(0)}; }
        internal static TextBlock Label(string text) {return new TextBlock {Text=text,Margin=new Thickness(0,8,0,4),TextWrapping=TextWrapping.Wrap};}
        internal static TextBox Input(string value,bool multi) { return new TextBox {Text=value??"",AcceptsReturn=multi,TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,
            Padding=new Thickness(8),VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden,MinHeight=multi?95:29}; }
        public static bool NewBook(Window owner,out string title,out string premise) {
            DockPanel root;StackPanel buttons;var w=Frame(owner,"新建小说",505,350,out root,out buttons);
            var form=new StackPanel(); root.Children.Add(form);form.Children.Add(Label("书名"));
            var name=Input("",false);form.Children.Add(name);
            form.Children.Add(Label("故事想法（可选）"));var idea=Input("",true);form.Children.Add(idea);
            var cancel=Button("取消",false);cancel.IsCancel=true;buttons.Children.Add(cancel);
            var start=Button("开始写作",true);buttons.Children.Add(start);
            start.Click+=(s,e)=>{if(name.Text.Trim().Length==0){name.Focus();return;} w.DialogResult=true;};
            w.ContentRendered+=(s,e)=>name.Focus();
            bool result=w.ShowDialog()==true;title=name.Text.Trim();premise=idea.Text.Trim();return result;
        }
        public static string Review(Window owner,string title,string generated,string target,bool append) {
            DockPanel root;StackPanel buttons;var w=Frame(owner,title,730,570,out root,out buttons);
            var note=Label(append?"采纳后将接在当前正文末尾。你可以先修改下方生成稿。":"采纳后将写入「"+target+"」。你可以先修改下方生成稿。");
            DockPanel.SetDock(note,Dock.Top);root.Children.Add(note);
            var editor=Input(generated,true);editor.FontSize=16;root.Children.Add(editor);
            var discard=Button("放弃这份生成稿",false);discard.IsCancel=true;buttons.Children.Add(discard);
            var accept=Button(append?"采纳并追加":"采纳到"+target,true);buttons.Children.Add(accept);
            accept.Click+=(s,e)=>{if(!string.IsNullOrWhiteSpace(editor.Text)) w.DialogResult=true;};
            return w.ShowDialog()==true?editor.Text:null;
        }
        public static bool Settings(Window owner,Preferences prefs) {
            DockPanel root;StackPanel buttons;var w=Frame(owner,"写作模型",555,465,out root,out buttons);
            var form=new StackPanel();root.Children.Add(new ScrollViewer {Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            form.Children.Add(Label("生成章节时使用"));var mode=new ComboBox {Padding=new Thickness(4)};
            mode.Items.Add("本机 Codex 登录");mode.Items.Add("OpenAI 兼容接口（支持本机模型）");form.Children.Add(mode);
            string exe=Engine.FindCodex();
            var tip=Label(exe==null?"使用 Codex 模式需要先安装并登录 Codex CLI。":"已找到本机 Codex。生成时会使用它当前登录的账号。");
            form.Children.Add(tip);var fields=new StackPanel();form.Children.Add(fields);
            fields.Children.Add(Label("接口根地址，例如 https://api.openai.com/v1"));var endpoint=Input(prefs.Endpoint,false);fields.Children.Add(endpoint);
            fields.Children.Add(Label("模型名称，填写服务端提供的模型 ID"));var model=Input(prefs.Model,false);fields.Children.Add(model);
            fields.Children.Add(Label("API 密钥（本机服务可留空）"));var secret=new PasswordBox {Padding=new Thickness(8)};
            secret.Password=Engine.Unprotect(prefs.ProtectedKey);fields.Children.Add(secret);
            mode.SelectionChanged+=(s,e)=>{fields.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;tip.Visibility=mode.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;};
            mode.SelectedIndex=prefs.Engine=="api"?1:0;
            var cancel=Button("取消",false);cancel.IsCancel=true;buttons.Children.Add(cancel);
            var save=Button("保存",true);buttons.Children.Add(save);save.Click+=(s,e)=>{
                try {
                    if(mode.SelectedIndex==1) {Engine.ChatUri(endpoint.Text);if(string.IsNullOrWhiteSpace(model.Text))throw new Exception("请填写模型名称。");}
                    string encrypted=Engine.Protect(secret.Password.Trim());
                    prefs.Engine=mode.SelectedIndex==1?"api":"codex";prefs.Endpoint=endpoint.Text.Trim();prefs.Model=model.Text.Trim();prefs.ProtectedKey=encrypted;w.DialogResult=true;
                }catch(Exception ex){MessageBox.Show(w,ex.Message,"模型设置");}
            };return w.ShowDialog()==true;
        }
    }
}
