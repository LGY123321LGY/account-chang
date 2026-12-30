using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

partial class PanelWindow {
    // Each window owns its brushes. Recolour the existing tree without replacing controls,
    // progress callbacks, expanded disclosures or keyboard focus.
    static readonly string[] ThemeIds={"dark","white","nature"};
    static readonly string[] ThemeNames={"深色主题","白色原生","青色自然"};
    static readonly string[] ThemeIcons={
        "M20.5,14 A9,9 0 1 1 10,3.5 A7.5,7.5 0 0 0 20.5,14 Z",
        "M17,12 A5,5 0 1 1 7,12 A5,5 0 1 1 17,12 M12,1 V3 M12,21 V23 M1,12 H3 M21,12 H23 M4,4 L5.5,5.5 M18.5,18.5 L20,20 M4,20 L5.5,18.5 M18.5,5.5 L20,4",
        "M6,18 C0,7 12,6 21,3 C21,17 16,22 6,18 Z M3,22 Q8,15 15,10"
    };
    // Roles        Dark       Windows light    Nature
    const string Ink="Ink";
    const string Muted="Muted";
    const string Accent="Accent";
    const string CanvasColor="CanvasColor";
    const string Tile="Tile";
    const string Edge="Edge";
    const string HoverFill="HoverFill";
    const string FocusStroke="FocusStroke";
    const string OnAccent="OnAccent";
    const string AccentHover="AccentHover";
    const string CloseHover="CloseHover";
    const string ToolHover="ToolHover";
    const string NavHover="NavHover";
    const string Minor="Minor";
    const string ScrollHandle="ScrollHandle";
    const string ScrollHover="ScrollHover";
    const string ActiveFill="ActiveFill";
    const string ActiveEdge="ActiveEdge";
    const string Verified="Verified";
    const string TeamText="TeamText";
    const string PlanText="PlanText";
    const string TeamFill="TeamFill";
    const string PlanFill="PlanFill";
    const string SecondaryInk="SecondaryInk";
    const string Danger="Danger";
    const string DetailHover="DetailHover";
    const string WarningInk="WarningInk";
    const string WarningFill="WarningFill";
    const string WarningEdge="WarningEdge";
    const string Positive="Positive";
    const string SectionFill="SectionFill";
    const string SelectorFill="SelectorFill";
    static readonly string[][] Palette={
        new[]{Ink,             "#F3F5FC", "#1B1B1B", "#143D38"},
        new[]{Muted,           "#A5AEC1", "#515963", "#40665F"},
        new[]{Accent,          "#B4C5FF", "#0067C0", "#006D61"},
        new[]{CanvasColor,     "#12141B", "#FFFFFF", "#E9F6EF"},
        new[]{Tile,            "#1D212C", "#F9FAFB", "#FAFFFB"},
        new[]{Edge,            "#303543", "#DADFE5", "#C0DFD1"},
        new[]{HoverFill,       "#292F40", "#EDF2F8", "#D8F0E6"},
        new[]{FocusStroke,     "#86ADFF", "#164E99", "#008578"},
        new[]{OnAccent,        "#101A39", "#FFFFFF", "#FFFFFF"},
        new[]{AccentHover,     "#CCDAFF", "#0058A6", "#00564D"},
        new[]{CloseHover,      "#B83249", "#FDDDDD", "#FFE1D8"},
        new[]{ToolHover,       "#303749", "#E6EAF0", "#CBE8DC"},
        new[]{NavHover,        "#1D222F", "#F2F5F8", "#DBF0E5"},
        new[]{Minor,           "#8A95AC", "#606974", "#4C6F69"},
        new[]{ScrollHandle,    "#485065", "#B3BBC5", "#99BBAD"},
        new[]{ScrollHover,     "#818DAA", "#737D8C", "#597F72"},
        new[]{ActiveFill,      "#1A2A2D", "#EDF7FF", "#D3F1E4"},
        new[]{ActiveEdge,      "#3F786C", "#79BAEF", "#69B19C"},
        new[]{Verified,        "#87E2C6", "#00589F", "#005B48"},
        new[]{TeamText,        "#92E3D4", "#106441", "#005242"},
        new[]{PlanText,        "#B9CBFF", "#134F93", "#275B72"},
        new[]{TeamFill,        "#213F40", "#D6F2E6", "#B9E6D3"},
        new[]{PlanFill,        "#293552", "#DDEBFF", "#D9EDF0"},
        new[]{SecondaryInk,    "#B6C0D4", "#475365", "#395F5B"},
        new[]{Danger,          "#F6A69C", "#B42318", "#A03224"},
        new[]{DetailHover,     "#34394A", "#E9EFF8", "#D7EEE1"},
        new[]{WarningInk,      "#F4CB88", "#825000", "#744100"},
        new[]{WarningFill,     "#30281F", "#FFF7E5", "#FFF6DB"},
        new[]{WarningEdge,     "#514333", "#ECD39A", "#E5CD90"},
        new[]{Positive,        "#81DDC0", "#11663A", "#00654D"},
        new[]{SectionFill,     "#181C26", "#F3F5F8", "#DFF1E8"},
        new[]{SelectorFill,    "#212634", "#EFF1F4", "#D2EADD"},
    };
    readonly System.Collections.Generic.Dictionary<string,SolidColorBrush> paints=new System.Collections.Generic.Dictionary<string,SolidColorBrush>();
    readonly Button[] themeChoices=new Button[ThemeIds.Length];
    int themeIndex;
    bool showThemeName;
    Brush Paint(string role){
        if(role=="Transparent")return Brushes.Transparent;
        if(role.StartsWith("#"))return (Brush)new BrushConverter().ConvertFromString(role);
        return paints[role];
    }
    void ApplyTheme(string id){
        themeIndex=Math.Max(0,Array.IndexOf(ThemeIds,id));
        foreach(var role in Palette){
            var color=(Color)ColorConverter.ConvertFromString(role[themeIndex+1]);
            // Styles may freeze their resource brushes. Replace those resources and
            // keep separate mutable brushes for controls with direct property values.
            frame.Resources[role[0]]=new SolidColorBrush(color);
            SolidColorBrush brush;
            if(paints.TryGetValue(role[0],out brush))brush.Color=color;
            else paints.Add(role[0],new SolidColorBrush(color));
        }
        if(themeChoices[0]!=null)UpdateSelector();
    }
    void UpdateSelector(){
        for(int i=0;i<themeChoices.Length;i++){
            var b=themeChoices[i];
            bool selected=i==themeIndex;
            b.Template=ButtonTemplate(selected?AccentHover:ToolHover,6);
            b.Background=selected?Paint(Accent):Brushes.Transparent;
            b.Content=selected&&showThemeName?(UIElement)WithIcon(ThemeIcons[i],ThemeNames[i],OnAccent,12)
                :Glyph(ThemeIcons[i],selected?OnAccent:Muted,16);
            b.Width=selected&&showThemeName?90:29;
            b.ToolTip=ThemeNames[i]+(selected?"（当前）":"");
            AutomationProperties.SetItemStatus(b,selected?"已选中":"");
        }
    }
    Border ThemeSelector(){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        for(int i=0;i<themeChoices.Length;i++){
            int choice=i;
            var b=Make(ThemeNames[i],"Transparent",Muted,ToolHover,6);
            b.Height=26;b.Padding=new Thickness(0);b.Margin=new Thickness(1,0,1,0);
            b.Click+=(s,e)=>{
                if(themeIndex==choice)return;
                ApplyTheme(ThemeIds[choice]);SaveSize();
            };
            row.Children.Add(b);themeChoices[i]=b;
        }
        UpdateSelector();
        frame.SizeChanged+=(s,e)=>{
            if(showThemeName==(frame.ActualWidth>=465))return;
            showThemeName=frame.ActualWidth>=465;UpdateSelector();
        };
        var group=new Border{Background=Paint(SelectorFill),Child=row,CornerRadius=new CornerRadius(8),
            Padding=new Thickness(1,2,1,2),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)};
        AutomationProperties.SetName(group,"界面主题");
        WindowChrome.SetIsHitTestVisibleInChrome(group,true);
        return group;
    }
}
