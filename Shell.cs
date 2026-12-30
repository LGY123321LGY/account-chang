using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

partial class PanelWindow {
    const string Transfer="M3,7 H20 L15,2 M21,17 H4 L9,22";
    const string People="M16,20 V18 C16,12 3,12 3,18 V20 M13,7 A3.5,3.5 0 1 1 6,7 A3.5,3.5 0 1 1 13,7 M17,4 Q22,7 17,10 M18,14 Q22,15 21,20";
    const string Layers="M2,7 L12,2 22,7 12,12 Z M2,12 L12,17 22,12 M2,17 L12,22 22,17";
    const string Refresh="M20,10 A8.3,8.3 0 1 0 19,17 M20,4 V10 H14";
    const string Check="M12,2 L21,6 Q21,18 12,22 Q3,18 3,6 Z M8,12 L11,15 16,9";
    const string Forward="M9,5 L16,12 9,19";
    readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly UniformGrid tabs=new UniformGrid{Rows=1,Columns=3,MaxWidth=630};
    readonly ScaleTransform scale=new ScaleTransform();
    readonly Grid frame=new Grid();
    Button maximize,zoomValue;
    TextBlock shortcut;
    int zoom=100;
    bool maximized;
    TextBlock Label(string s,int px=14,string color=Ink){
        return new TextBlock{Text=s,FontSize=px,Foreground=Paint(color),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,3,0,3)};
    }
    TextBlock Heading(string s,int size=19){
        var t=Label(s,size);t.FontWeight=FontWeights.SemiBold;return t;
    }
    TextBlock Short(string s,int size,string color){
        var t=Label(s,size,color);
        t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;t.ToolTip=s;
        return t;
    }
    UIElement Glyph(string path,string color,int size=16){
        var canvas=new Canvas{Width=24,Height=24};
        canvas.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(path),Stroke=Paint(color),StrokeThickness=1.9,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round});
        return new Viewbox{Width=size,Height=size,Child=canvas,VerticalAlignment=VerticalAlignment.Center};
    }
    StackPanel WithIcon(string path,string s,string color,int size=14){
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        row.Children.Add(Glyph(path,color,size+3));
        var text=Label(s,size,color);text.Margin=new Thickness(7,0,0,0);text.FontWeight=FontWeights.Medium;
        row.Children.Add(text);return row;
    }
    static void DockAt(DockPanel row,UIElement item,Dock side=Dock.Right){
        DockPanel.SetDock(item,side);row.Children.Add(item);
    }
    Button Make(string text,string bg=Tile,string fg=Ink,string hover=HoverFill,int radius=8){
        var b=new Button{Content=text,FontSize=13,Foreground=Paint(fg),Background=Paint(bg),BorderBrush=Paint("Transparent"),
            HorizontalContentAlignment=HorizontalAlignment.Center,Padding=new Thickness(11,8,11,8),Cursor=Cursors.Hand};
        AutomationProperties.SetName(b,text);
        b.Template=ButtonTemplate(hover,radius);return b;
    }
    static ControlTemplate ButtonTemplate(string hover,int radius){
        var border=new FrameworkElementFactory(typeof(Border));border.Name="surface";
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Button.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty,new Thickness(1));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.MarginProperty,new TemplateBindingExtension(Button.PaddingProperty));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Button.HorizontalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        border.AppendChild(presenter);
        var tpl=new ControlTemplate(typeof(Button)){VisualTree=border};
        Action<DependencyProperty,bool,DependencyProperty,object> trigger=(property,value,style,arg)=>{
            var tr=new Trigger{Property=property,Value=value};
            tr.Setters.Add(new Setter(style,arg,"surface"));tpl.Triggers.Add(tr);
        };
        trigger(IsMouseOverProperty,true,Border.BackgroundProperty,new DynamicResourceExtension(hover));
        trigger(IsKeyboardFocusedProperty,true,Border.BorderBrushProperty,new DynamicResourceExtension(FocusStroke));
        trigger(Button.IsPressedProperty,true,OpacityProperty,0.75);
        trigger(IsEnabledProperty,false,OpacityProperty,0.46);
        return tpl;
    }
    Button Standard(string text,bool primary=false){
        var b=primary?Make(text,Accent,OnAccent,AccentHover):Make(text);
        b.MinHeight=38;b.Margin=new Thickness(0,4,0,4);
        b.BorderBrush=Paint(primary?Accent:Edge);
        return b;
    }
    Button Command(string name,Action action,bool primary=false){
        var b=Standard(name,primary);
        var t=Label(name,13,primary?OnAccent:Ink);t.Margin=new Thickness(0);t.TextAlignment=TextAlignment.Center;
        b.Content=t;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.Click+=(s,e)=>{if(!busy)try{action();}catch{Report("操作失败，请检查目录和访问权限。");}};
        return b;
    }
    Button ActionButton(string caption,Action action,bool accent=false){
        var b=Command(caption,action,accent);box.Children.Add(b);return b;
    }
    void Text(string s,int px=13,string color=Muted){box.Children.Add(Label(s,px,color));}
    void Line(){box.Children.Add(new Border{Height=1,Background=Paint(Edge),Margin=new Thickness(0,15,0,13)});}
    Button Tool(string name,string path,Action action,bool title=false){
        var b=Make(name,"Transparent",Muted,name=="关闭"?CloseHover:ToolHover,title?0:5);
        b.Padding=new Thickness(0);b.Width=title?41:26;b.Height=title?34:25;
        b.Content=Glyph(path,title?Ink:Muted,title?16:14);b.ToolTip=name;
        b.Click+=(s,e)=>action();
        if(title)WindowChrome.SetIsHitTestVisibleInChrome(b,true);
        return b;
    }
    DockPanel Caption(){
        var bar=new DockPanel{Height=46,Margin=new Thickness(17,0,6,0)};
        DockAt(bar,Tool("关闭","M5,5 L19,19 M5,19 L19,5",Close,true));
        maximize=Tool("最大化","M5,5 H19 V19 H5 Z",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized,true);
        DockAt(bar,maximize);
        DockAt(bar,Tool("最小化","M4,12 H20",()=>WindowState=WindowState.Minimized,true));
        DockAt(bar,ThemeSelector());
        DockAt(bar,new Border{Width=25,Height=25,CornerRadius=new CornerRadius(7),Background=Paint(Accent),Child=Glyph(Transfer,OnAccent,18)},Dock.Left);
        var brand=Heading("Codex Switcher",15);brand.FontFamily=new FontFamily("Segoe UI Semibold");brand.Margin=new Thickness(10,0,0,0);
        bar.SizeChanged+=(s,e)=>brand.Text=bar.ActualWidth<392?"Codex":"Codex Switcher";
        bar.Children.Add(brand);return bar;
    }
    void StateChangedUI(){
        if(WindowState!=WindowState.Minimized)maximized=WindowState==WindowState.Maximized;
        frame.Margin=new Thickness(maximized?SystemParameters.WindowResizeBorderThickness.Left+SystemParameters.WindowNonClientFrameThickness.Left:0);
        maximize.Content=Glyph(maximized?"M4,8 H16 V20 H4 Z M8,8 V4 H20 V16 H16":"M5,5 H19 V19 H5 Z",Ink);
        maximize.ToolTip=maximized?"还原":"最大化";AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
    }
    void Navigation(){
        shortcut.Text=hot||preview?"Ctrl + Alt + A    显示 / 隐藏":"从托盘显示或隐藏";
        tabs.Children.Clear();
        for(int i=0;i<3;i++){
            int dest=new[]{0,1,3}[i];bool selected=dest==(page==2?1:page==4?0:page);
            string name=new[]{"切换账号","账号管理","共享环境"}[i];
            var b=Command(name,()=>{target=observed=null;page=dest;Draw();});
            b.Template=ButtonTemplate(NavHover,4);b.BorderBrush=b.Background=Brushes.Transparent;
            b.Content=WithIcon(new[]{Transfer,People,Layers}[i],name,selected?Accent:Muted,13);
            b.Padding=new Thickness(0);b.Margin=new Thickness(0,1,0,1);
            tabs.Children.Add(new Border{BorderBrush=selected?Paint(Accent):Brushes.Transparent,BorderThickness=new Thickness(0,0,0,2),Child=b});
        }
    }
    DockPanel Footer(){
        var foot=new DockPanel{Height=39,Margin=new Thickness(18,0,19,0)};
        DockAt(foot,Tool("放大  Ctrl + 加号","M4,12 H20 M12,4 V20",()=>Zoom(zoom+10)));
        zoomValue=Make("100%","Transparent",Muted);zoomValue.Padding=new Thickness(0);zoomValue.Width=48;zoomValue.Height=25;
        zoomValue.ToolTip="重置缩放  Ctrl + 0";zoomValue.Click+=(s,e)=>Zoom(100);AutomationProperties.SetName(zoomValue,"重置缩放");
        DockAt(foot,zoomValue);
        DockAt(foot,Tool("缩小  Ctrl + 减号","M4,12 H20",()=>Zoom(zoom-10)));
        shortcut=Short("",11,Muted);DockAt(foot,shortcut,Dock.Left);
        var version=Label("v0.11.1",11,Minor);version.Margin=new Thickness(15,0,0,0);foot.Children.Add(version);
        return foot;
    }
    void Zoom(int value){
        zoom=Math.Max(80,Math.Min(140,value));
        scale.ScaleX=scale.ScaleY=zoom/100d;zoomValue.Content=zoom+"%";
    }
    void InitShell(){
        Title="Codex Switcher  ·  账号助手";WindowStartupLocation=WindowStartupLocation.CenterScreen;
        ResizeMode=ResizeMode.CanResize;SizeToContent=SizeToContent.Manual;
        ApplyTheme("dark");
        Background=Paint(CanvasColor);FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=40,ResizeBorderThickness=new Thickness(6),
            GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        var body=new DockPanel{Background=Background};
        DockAt(body,Caption(),Dock.Top);
        DockAt(body,new Border{BorderBrush=Paint(Edge),BorderThickness=new Thickness(0,0,0,1),Child=tabs},Dock.Top);
        DockAt(body,new Border{BorderBrush=Paint(Edge),BorderThickness=new Thickness(0,1,0,0),Child=Footer()},Dock.Bottom);
        box.LayoutTransform=scale;box.MaxWidth=930;box.Margin=new Thickness(18,15,18,16);
        // Local style only. Keep the named Track for keyboard, page and thumb scrolling.
        scroll.Resources.Add(typeof(ScrollBar),System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>
  <Setter Property='Width' Value='12'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Track Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
          <Track.Resources>
            <Style TargetType='RepeatButton'>
              <Setter Property='Focusable' Value='False'/>
              <Setter Property='Template'>
                <Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value>
              </Setter>
            </Style>
          </Track.Resources>
          <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
          <Track.Thumb>
            <Thumb>
              <Thumb.Template>
                <ControlTemplate TargetType='Thumb'>
                  <Border Background='Transparent'><Border Name='bar' Background='{DynamicResource ScrollHandle}' Margin='2,3,4,3' CornerRadius='3'/></Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bar' Property='Background' Value='{DynamicResource ScrollHover}'/></Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Thumb.Template>
            </Thumb>
          </Track.Thumb>
          <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
        </Track>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>"));
        scroll.Content=box;body.Children.Add(scroll);
        frame.Children.Add(body);
        var grip=new Border{Width=17,Height=17,VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Right,
            Background=Brushes.Transparent,Child=Glyph("M6,21 L21,6 M14,21 L21,14",Minor,15),Cursor=Cursors.SizeNWSE};
        WindowChrome.SetResizeGripDirection(grip,ResizeGripDirection.BottomRight);
        frame.Children.Add(grip);Content=frame;
        StateChanged+=(s,e)=>{StateChangedUI();grip.Visibility=maximized?Visibility.Collapsed:Visibility.Visible;};
        PreviewMouseWheel+=(s,e)=>{if(Keyboard.Modifiers==ModifierKeys.Control){Zoom(zoom+Math.Sign(e.Delta)*10);e.Handled=true;}};
        PreviewKeyDown+=(s,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.OemPlus||e.Key==Key.Add)Zoom(zoom+10);
            else if(e.Key==Key.OemMinus||e.Key==Key.Subtract)Zoom(zoom-10);
            else if(e.Key==Key.D0||e.Key==Key.NumPad0)Zoom(100);
            else return;
            e.Handled=true;
        };
        var area=SystemParameters.WorkArea;
        MinWidth=Math.Min(360,area.Width);MinHeight=Math.Min(370,area.Height);
        int width=490,height=576;
        if(!preview)try{
            var f=new FileInfo(Path.Combine(Vault.Root,"window.txt"));
            if(f.Exists&&f.Length<128&&!f.Attributes.HasFlag(FileAttributes.ReparsePoint)){
                var p=File.ReadAllText(f.FullName).Split(',');
                int x,y,z;
                if(p.Length==5)ApplyTheme(p[4].Trim());
                if(p.Length>=4&&int.TryParse(p[0],out x)&&int.TryParse(p[1],out y)&&int.TryParse(p[2],out z)&&x>0&&y>0){
                    width=x;height=y;Zoom(z);maximized=p[3]=="1";
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        Width=Math.Max(MinWidth,Math.Min(area.Width,width));Height=Math.Max(MinHeight,Math.Min(area.Height,height));
        if(maximized)WindowState=WindowState.Maximized;
    }
    void SaveSize(){
        if(preview)return;
        try{
            var r=RestoreBounds;
            if(r.IsEmpty||r.Width<=0||r.Height<=0)return;
            var file=Path.Combine(DeskPair.SafeDirectory(Vault.Root),"window.txt");
            var temp=file+"."+Guid.NewGuid().ToString("N");
            File.WriteAllText(temp,String.Join(",",Math.Round(r.Width),Math.Round(r.Height),zoom,maximized?1:0,ThemeIds[themeIndex]));
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
