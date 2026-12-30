using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading.Tasks;

class ButtonCheck {
    static Button Find(DependencyObject parent,string name="添加账号"){
        var b=parent as Button;
        if(b!=null&&System.Windows.Automation.AutomationProperties.GetName(b)==name)return b;
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()){
            var found=Find(child,name);if(found!=null)return found;
        }
        return null;
    }
    static int LayoutTest(PanelWindow window){
        var root=(FrameworkElement)window.Content;
        Action<int,int> layout=(w,h)=>{
            root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
            if(root.ActualWidth>w+1||root.ActualHeight>h+1)throw new Exception("overflow");
        };
        Action<string> click=name=>{
            var b=Find(root,name);
            if(b==null||!b.IsEnabled)throw new Exception("missing control "+name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        if(window.ResizeMode!=ResizeMode.CanResize||System.Windows.Shell.WindowChrome.GetWindowChrome(window).ResizeBorderThickness.Right<5)throw new Exception("resize");
        layout(490,576);
        if(Find(root)==null)throw new Exception("add");
        var add=Find(root);
        Action<string,string,string> theme=(name,canvas,accent)=>{
            click(name);layout(490,576);
            if(window.Background.ToString()!="#FF"+canvas||add.Background.ToString()!="#FF"+accent||
               !Object.ReferenceEquals(add,Find(root))||
               System.Windows.Automation.AutomationProperties.GetItemStatus(Find(root,name))!="已选中")
                throw new Exception("live theme "+name);
        };
        theme("白色原生","FFFFFF","0067C0");
        theme("青色自然","E9F6EF","006D61");
        theme("深色主题","12141B","B4C5FF");
        for(int n=0;n<4;n++)click("放大  Ctrl + 加号");
        layout(360,370);
        click("青色自然");layout(360,370);
        if(Math.Abs(((System.Windows.Media.ScaleTransform)window.Body.LayoutTransform).ScaleX-1.4)>0.001)throw new Exception("zoom");
        click("重置缩放");layout(930,460);
        var list=Find(root,"切换 · personal@example.invalid");
        var tools=Find(root,"核对桌面账号");
        if(tools.TranslatePoint(new Point(),root).X<list.TranslatePoint(new Point(),root).X+list.ActualWidth)throw new Exception("columns");
        layout(400,640);
        if(tools.TranslatePoint(new Point(),root).Y<list.TranslatePoint(new Point(),root).Y+list.ActualHeight)throw new Exception("stack");
        click("账号管理");layout(400,540);click("管理 · personal@example.invalid");layout(400,540);
        click("返回账号管理");click("共享环境");layout(490,625);
        click("展开核对旧配置与恢复项目");layout(490,625);click("白色原生");layout(490,625);click("收起核对旧配置与恢复项目");
        click("切换账号");layout(490,576);
        if(Find(root,"当前 · team@example.invalid")==null)throw new Exception("current account");
        Console.WriteLine("PASS three live themes, disclosure retained, sample layout, resize border, zoom/reset, columns, navigation, disclosure, active account");
        return 0;
    }
    [STAThread] static int Main(string[] args){
        var app=new Application();
        var window=new PanelWindow(true);
        if(args.Length==1&&args[0]=="--layout"){
            try{return LayoutTest(window);}
            catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+" "+ex.Message);Console.Error.WriteLine(ex.StackTrace);return 1;}
        }
        var box=window.Body;
        const string mail="test@example.invalid";
        if(Official.Match("切换账号",new[]{mail},mail)!=0||Official.Match("个人账户",new[]{mail},mail)!=-1||Official.Match("切换账号",new[]{mail,mail},mail)!=-1||Official.Match("切换账号",new[]{"x"+mail},mail)!=-1)return 2;
        Console.WriteLine("PASS strict account picker");
        string link=null;bool copied=false;
        window.CopyLink=url=>{copied=Official.Trusted(url)&&url==link;};
        bool received=false;
        window.OpenBrowser=url=>{link=url;received=Official.Trusted(url);};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        var clock=Stopwatch.StartNew();
        int waited=0;
        timer.Tick+=(s,e)=>{
            string status=window.StatusText;
            if(received&&status.Contains("等待官方回调")){
                                if(++waited==2){
                    var b=box.Children.OfType<Button>().Single(x=>Object.Equals(x.Content,"复制网页登录链接"));
                    if(!b.IsEnabled)throw new Exception();
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(!copied)throw new Exception();
                    Console.WriteLine("PASS copy button forwards exact active URL to test sink");
                }
                if(waited==15){
                    Console.WriteLine("PASS WPF add button reached official login URL and waited for 3 seconds");
                    box.Children.OfType<Button>().Single(b=>Object.Equals(b.Content,"取消登录")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            }
            if(waited>=15&&status.Contains("登录已取消")){Console.WriteLine("PASS explicit cancel");app.Shutdown(0);}
            if(clock.Elapsed.TotalSeconds>85||status.Contains("失败")||status.Contains("未找到")){Console.WriteLine("FAIL login stage");app.Shutdown(1);}
        };
        timer.Start();
        app.Dispatcher.BeginInvoke(new Action(()=>Find(box).RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
        return app.Run();
    }
}
