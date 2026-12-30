using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Diagnostics;
using System.IO;

partial class PanelWindow {
    Border Surface(UIElement child,string bg=Tile,string edge=Edge,int padding=14){
        return new Border{Child=child,Background=Paint(bg),BorderBrush=Paint(edge),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(11),Padding=new Thickness(padding)};
    }
    UIElement Avatar(int n){
        // Small landscape silhouettes stay crisp at any display scale.
        var art=new Canvas{Width=42,Height=42,Clip=new RectangleGeometry(new Rect(0,0,42,42),12,12)};
        string[][] colors={new[]{"#ADBFFF","#F3EEFF","#748AD9","#374F9E"},new[]{"#94E0D7","#FFF6D6","#4CB6AA","#1D6E76"},
            new[]{"#FFCFB0","#FFF4D1","#DC876B","#973F51"},new[]{"#E3C5FF","#FFF5ED","#A387DB","#675391"}};
        var p=colors[n%colors.Length];art.Background=Paint(p[0]);
        int x=n%2==0?28:14;
        art.Children.Add(new System.Windows.Shapes.Path{Fill=Paint(p[1]),Data=new EllipseGeometry(new Point(x,13),6,6)});
        art.Children.Add(new System.Windows.Shapes.Path{Fill=Paint(p[2]),Data=Geometry.Parse(n%2==0?"M0,23 Q9,10 22,22 T42,20 V42 H0 Z":"M0,31 L14,21 19,24 31,14 42,23 V42 H0 Z")});
        art.Children.Add(new System.Windows.Shapes.Path{Fill=Paint(p[3]),Data=Geometry.Parse(n%2==0?"M0,34 Q18,32 32,21 Q37,17 42,17 V42 H0 Z":"M0,22 Q17,23 24,30 T42,33 V42 H0 Z")});
        return new Viewbox{Width=41,Height=41,Child=art,Margin=new Thickness(0,0,12,0),VerticalAlignment=VerticalAlignment.Center};
    }
    Button Card(Account a,int n,bool edit){
        var match=Official.CompareDesktop(a,api.LastDesktop);
        bool active=!edit&&match=="verified";
        string action=edit?"管理":String.IsNullOrEmpty(a.Profile)?"授权":active?"当前":match=="email_only"?"邮箱匹配":"切换";
        var b=Command(action+" · "+a.Email,()=>{if(edit){target=a;observed=null;page=2;Draw();}else SelectAccount(a);});
        b.Background=Paint(active?ActiveFill:Tile);b.BorderBrush=Paint(active?ActiveEdge:Edge);
        b.Padding=new Thickness(14,12,12,12);
        var row=new DockPanel();
        var right=WithIcon(active?Check:edit?Forward:Transfer,action,active?Verified:Accent,12);DockAt(row,right);
        var pic=Avatar(n);DockAt(row,pic,Dock.Left);
        var fields=new StackPanel{Margin=new Thickness(0,0,9,0)};
        var head=new DockPanel{HorizontalAlignment=HorizontalAlignment.Left};
        if(!String.IsNullOrWhiteSpace(a.Plan)){
            string plan=Char.ToUpperInvariant(a.Plan[0])+a.Plan.Substring(1);
            var tag=Short(plan,11,n%2==1?TeamText:PlanText);tag.Margin=new Thickness(7,1,7,2);tag.MaxWidth=76;
            DockAt(head,new Border{Background=Paint(n%2==1?TeamFill:PlanFill),Child=tag,CornerRadius=new CornerRadius(5),
                Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        }
        var title=Short(String.IsNullOrWhiteSpace(a.Workspace)?"未确认工作区":a.Workspace,15,Ink);title.FontWeight=FontWeights.SemiBold;
        head.Children.Add(title);fields.Children.Add(head);
        fields.Children.Add(Short(a.Email,13,SecondaryInk));row.Children.Add(fields);
        b.Content=row;b.ToolTip=a.Email+"  ·  "+a.Workspace;
        b.SizeChanged+=(s,e)=>{pic.Visibility=b.ActualWidth<298?Visibility.Collapsed:Visibility.Visible;};
        return b;
    }
    Button Quiet(string text,Action action,bool destructive=false){
        var b=Command(text,action);
        b.Background=b.BorderBrush=Brushes.Transparent;
        b.Content=Label(text,13,destructive?Danger:Accent);
        b.HorizontalContentAlignment=HorizontalAlignment.Center;
        b.Padding=new Thickness(5,3,5,3);b.MinHeight=29;b.Margin=new Thickness(0);
        return b;
    }
    UIElement Scope(string name,string description,string color){
        var line=new DockPanel{Margin=new Thickness(0,1,0,1)};
        var tag=Label(name,13,color);tag.Width=49;tag.VerticalAlignment=VerticalAlignment.Top;
        DockAt(line,tag,Dock.Left);line.Children.Add(Label(description,13,Muted));
        return line;
    }
    static UIElement Duo(Button left,Button right){
        var grid=new UniformGrid{Columns=2};
        left.Margin=new Thickness(0,5,4,0);right.Margin=new Thickness(4,5,0,0);
        grid.Children.Add(left);grid.Children.Add(right);
        grid.SizeChanged+=(s,e)=>{
            bool narrow=grid.ActualWidth<230;
            if(narrow==(grid.Columns==1))return;
            grid.Columns=narrow?1:2;
            left.Margin=new Thickness(0,5,narrow?0:4,0);right.Margin=new Thickness(narrow?0:4,5,0,0);
        };
        return grid;
    }
    StackPanel Details(string title,UIElement child,string color=Accent,bool expanded=false){
        var stack=new StackPanel{Margin=new Thickness(0,2,0,2)};
        var b=Make(title,"Transparent",color,DetailHover);
        b.Padding=new Thickness(4,4,6,4);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        var row=new DockPanel();
        var icon=new Border{Child=Glyph(Forward,color,14),Margin=new Thickness(6,0,0,0),RenderTransformOrigin=new Point(0.5,0.5)};
        DockAt(row,icon);row.Children.Add(Label(title,13,color));b.Content=row;
        Action update=()=>{
            child.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
            icon.RenderTransform=new RotateTransform(expanded?90:0);
            AutomationProperties.SetName(b,(expanded?"收起":"展开")+title);
        };
        b.Click+=(s,e)=>{expanded=!expanded;update();};
        update();stack.Children.Add(b);stack.Children.Add(child);return stack;
    }
    UIElement Warning(){
        var pending=vault.Accounts.FirstOrDefault(x=>x.Profile!=null&&x.Profile==vault.Destination);
        var back=vault.Accounts.FirstOrDefault(x=>x.Profile!=null&&x.Profile==vault.Previous);
        var options=new StackPanel();
        if(pending!=null){
            options.Children.Add(Label("目标账号  "+pending.Email+" · "+pending.Workspace,12));
            if(WaitingForExit(vault.Phase))options.Children.Add(Command("退出后继续切换",()=>SelectAccount(pending),true));
            else options.Children.Add(Command("重新核验桌面身份",Identify));
            if(vault.Phase=="hidden"||vault.Phase=="email_only")
                options.Children.Add(Command("记录人工确认",()=>{
                    if(Ask("已亲自在当前客户端核对邮箱、工作区与目标一致？此操作只记录人工确认。")&&
                       Commit(()=>{vault.ManualProfile=pending.Profile;vault.Phase=null;}))Report("已记录人工确认，未通过自动核验。");
                }));
        }
        if(back!=null)options.Children.Add(Command("恢复已核对的配置 · "+back.Email,()=>SelectAccount(back)));
        options.Children.Add(Command("放弃本次核验并清除提醒",()=>Commit(()=>vault.Phase=null)));
        var detail=Details("切换未确认 · "+PhaseLabel(vault.Phase),options,WarningInk,
            WaitingForExit(vault.Phase)||vault.Phase=="mismatch");detail.Margin=new Thickness(0);
        var warning=Surface(detail,WarningFill,WarningEdge,4);warning.Margin=new Thickness(0,2,0,9);
        return warning;
    }
    void AccountList(DeskPair pair,bool linked){
        bool edit=page==1;
        var main=new StackPanel();var side=new StackPanel();
        var header=new DockPanel{Margin=new Thickness(0,0,0,7)};
        var add=Command("添加账号",Login,true);add.Content=WithIcon("M4,12 H20 M12,4 V20","添加账号",OnAccent,13);
        add.ToolTip="通过官方网页登录";add.Padding=new Thickness(11,6,11,6);add.MinHeight=34;add.Margin=new Thickness(0);
        DockAt(header,add);
        var h=new StackPanel{Orientation=Orientation.Horizontal};
        h.Children.Add(Heading(edit?"账号管理":"我的账号"));
        var count=Label(vault.Accounts.Count.ToString(),14,Muted);count.Margin=new Thickness(9,3,0,0);h.Children.Add(count);
        header.Children.Add(h);main.Children.Add(header);
        if(vault.Accounts.Count==0)main.Children.Add(Surface(Label("点击「添加账号」，在浏览器中登录 ChatGPT。",13,Muted)));
        int n=0;
        foreach(var a in vault.Accounts)main.Children.Add(Card(a,n++,edit));
        foreach(var id in vault.Pending)main.Children.Add(Command("检查未完成的授权  ·  "+id.Substring(0,8),()=>Recover(id)));
        if(edit){
            side.Children.Add(Heading("管理选项",15));
            side.Children.Add(Label("选择账号可检查授权、打开 CLI 或移除本机记录。",13,Muted));
            side.Children.Add(Command("打开脱敏诊断日志",()=>Process.Start("notepad.exe","\""+Path.Combine(Vault.Root,"events.log")+"\"")));
        }else{
            if(vault.Phase!=null)side.Children.Add(Warning());
            var env=new StackPanel();
            var title=new DockPanel();
            var status=Label(linked?"●  自动同步":pair!=null?"已暂停":"未开启",12,linked?Positive:Muted);
            DockAt(title,status);
            var name=WithIcon(Layers,"共享环境",Ink,14);name.HorizontalAlignment=HorizontalAlignment.Left;
            title.Children.Add(name);env.Children.Add(title);
            env.Children.Add(Label(linked?pair.Members.Count+" 个账号共享项目、对话和配置。":"各账号独立使用本地历史。",13,Muted));
            var owner=linked?vault.Accounts.FirstOrDefault(a=>a.Profile!=null&&a.Profile==pair.Owner):null;
            var verify=Command("核对桌面账号",Identify);
            verify.Content=WithIcon(Check,"核对身份",Ink,12);
            if(owner!=null){
                var refresh=Command("重启并刷新当前侧栏",()=>{target=owner;observed=null;RefreshDesktop(true);});
                refresh.Content=WithIcon(Refresh,"重启刷新侧栏",Ink,12);refresh.ToolTip="重启 Codex 并刷新 "+owner.Email+" 的侧栏";
                refresh.Padding=verify.Padding=new Thickness(1,7,1,7);
                env.Children.Add(Duo(verify,refresh));
            }else env.Children.Add(verify);
            side.Children.Add(Surface(env,SectionFill,Edge,12));
            var hint=Label("切换会重启 Codex，请先保存任务。",12,Muted);hint.Margin=new Thickness(2,10,0,0);side.Children.Add(hint);
        }
        var layout=new Grid();layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(0)});
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        layout.Children.Add(main);layout.Children.Add(side);Grid.SetRow(side,1);
        side.Margin=new Thickness(0,13,0,0);
        layout.SizeChanged+=(s,e)=>{
            bool wide=layout.ActualWidth>=700;
            if(wide==(Grid.GetColumn(side)==1))return;
            layout.ColumnDefinitions[1].Width=new GridLength(wide?325:0);
            Grid.SetColumn(side,wide?1:0);Grid.SetRow(side,wide?0:1);
            side.Margin=wide?new Thickness(22,2,0,0):new Thickness(0,13,0,0);
        };
        box.Children.Add(layout);
    }
    void Fold(int index,string title){
        var contents=new StackPanel();
        while(box.Children.Count>index){
            var child=box.Children[index];box.Children.RemoveAt(index);contents.Children.Add(child);
        }
        box.Children.Add(Details(title,contents));
    }
    void ProgressPage(string name,string account,string status){
        box.Children.Clear();scroll.ScrollToTop();
        box.Children.Add(Heading(name));
        if(account!=null)Text(account);
        box.Children.Add(new ProgressBar{Height=3,IsIndeterminate=true,Foreground=Paint(Accent),Background=Paint(Edge),BorderThickness=new Thickness(0),Margin=new Thickness(0,16,0,15)});
        info=Label(status,14,Accent);box.Children.Add(info);
    }
    internal StackPanel Body {get{return box;}}
    internal string StatusText {get{return info.Text;}}
}
