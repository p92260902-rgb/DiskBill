using System;
using System.IO;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Windows.Automation;

namespace DiskBill
{
    internal partial class MainWindow : Window
    {
        const string Ink = "#1C2B2A", Muted = "#63726F", Line = "#E1E6E3", Paper = "#FFFFFF";
        const string Teal = "#087764", Orange = "#D8491B", CanvasColor = "#EEF1EF", Warm = "#FFF0E9";
        const string Plain = "Segoe UI, Microsoft YaHei UI", Mono = "Consolas, Microsoft YaHei UI";
        static readonly Dictionary<string, SolidColorBrush> palette = new Dictionary<string, SolidColorBrush>();
        bool english;
        string L(string cn, string en) { return english ? en : cn; }

        static SolidColorBrush B(string color)
        {
            SolidColorBrush b;
            if (!palette.TryGetValue(color, out b))
            {
                b = (SolidColorBrush)new BrushConverter().ConvertFromString(color);
                b.Freeze(); palette[color] = b;
            }
            return b;
        }

        static Thickness Gap(double left=0, double top=0, double right=0, double bottom=0)
        { return new Thickness(left, top, right, bottom); }

        static TextBlock T(string value, double size = 14, string color = Ink, bool bold=false, bool mono=false)
        {
            return new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Foreground = B(color),
                FontSize = size, FontFamily = new FontFamily(mono ? Mono : Plain),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        }
        static TextBlock Para(string text, int size=13, string color=Muted)
        {
            var t = T(text, size, color); t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = size * 1.65; return t;
        }
        static StackPanel Stack(bool horizontal=false)
        { return new StackPanel { Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical }; }

        static Border Box(UIElement child, string bg = Paper, double radius=0, double pad=0)
        {
            return new Border { Child=child, Background=B(bg), CornerRadius=new CornerRadius(radius),
                Padding=new Thickness(pad) };
        }
        static Grid Columns(params double[] widths)
        {
            var g = new Grid();
            foreach (double w in widths) g.ColumnDefinitions.Add(new ColumnDefinition {
                Width = w == 0 ? GridLength.Auto : w < 0 ? new GridLength(-w,GridUnitType.Star) : new GridLength(w) });
            return g;
        }
        static void Put(Grid g, UIElement el, int col=0)
        { Grid.SetColumn(el,col); g.Children.Add(el); }
        static void DockAt(DockPanel d, UIElement el, Dock side)
        { DockPanel.SetDock(el,side); d.Children.Add(el); }
        static void Add(Panel parent, FrameworkElement child, double top=0, double bottom=0)
        { child.Margin=Gap(0,top,0,bottom); parent.Children.Add(child); }
        static FrameworkElement Rule(bool dashed=false)
        {
            if (!dashed) return Box(null, Line, 0, 0).WithHeight(1);
            return new Line { X2=20, Stroke=B("#9CA9A5"), StrokeThickness=1,
                Stretch=Stretch.Fill, Height=1, StrokeDashArray=new DoubleCollection { 4, 4 } };
        }
        static TextBlock Glyph(string code, double size=15, string color=Ink)
        {
            var v=T(code,size,color); v.FontFamily=new FontFamily("Segoe MDL2 Assets");
            v.TextTrimming=TextTrimming.None; v.HorizontalAlignment=HorizontalAlignment.Center;
            return v;
        }
        static Button Btn(string text, Action action, string bg="Transparent", string color=Ink,
            string icon=null, bool outline=false)
        {
            var button = new Button { Background = B(bg), Foreground=B(color), MinHeight=33,
                VerticalAlignment=VerticalAlignment.Center, HorizontalContentAlignment=HorizontalAlignment.Center };
            var content=Stack(true);
            if (icon != null)
            {
                var mark=Glyph(icon,15,color); mark.Margin=Gap(0,0,text.Length>0?8:0);
                content.Children.Add(mark);
            }
            if (text.Length > 0) content.Children.Add(T(text,13,color,true));
            button.Content=content; button.BorderBrush=B(outline ? "#D3DBD7" : "Transparent");
            AutomationProperties.SetName(button,text);
            button.Click += (s,e)=> { e.Handled=true; action(); };
            return button;
        }
        static Button IconButton(string icon, string hint, Action act)
        {
            var b=Btn("",act,"Transparent",Muted,icon); b.ToolTip=hint;
            b.Padding=new Thickness(9); AutomationProperties.SetName(b,hint); return b;
        }
        static ScrollViewer Scroll(UIElement content)
        {
            return new ScrollViewer { Content=content, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, PanningMode=PanningMode.VerticalOnly };
        }
        static FrameworkElement Logo()
        {
            var canvas=new Canvas { Width=32,Height=32 };
            var shape=new System.Windows.Shapes.Path { Fill=B(Paper),
                Data=Geometry.Parse("M 8,6 L 24,6 24,26 20,23 16,26 12,23 8,26 Z M 11,10 L 21,10 21,12 11,12 Z M 11,15 L 18,15 18,17 11,17 Z") };
            canvas.Children.Add(shape); return Box(canvas,"#EB5627",8);
        }
        static string Size(long bytes)
        {
            string[] units={"B","KiB","MiB","GiB","TiB","PiB","EiB"};
            double v = Math.Abs((double)bytes); int n=0;
            while (v>=1024 && n<units.Length-1) { v/=1024; n++; }
            return v.ToString(n==0 ? "0" : v>=100 ? "0.#" : "0.##",System.Globalization.CultureInfo.InvariantCulture)+" "+units[n];
        }
        static string Signed(long delta)
        { return (delta>0 ? "+" : delta<0 ? "−" : "")+Size(delta); }
        static string Time(DateTime utc)
        { return utc.ToLocalTime().ToString("MM-dd HH:mm:ss"); }
        static string Num(int n)
        { return n.ToString("N0",System.Globalization.CultureInfo.InvariantCulture); }
        static Border Track(double fraction, string color, double h=5)
        {
            var g=Columns(-Math.Max(0.00001,fraction),-Math.Max(0.00001,1-fraction));
            if (fraction>0) Put(g,Box(null,color,h/2));
            return Box(g,"#E8ECE9",h/2).WithHeight(h);
        }
        void Theme()
        {
            using (Stream stream=typeof(MainWindow).Assembly.GetManifestResourceStream("Theme.xaml"))
                Resources=(ResourceDictionary)XamlReader.Load(stream);
            FontFamily=new FontFamily(Plain); Foreground=B(Ink); Background=B(Paper);
            UseLayoutRounding=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Title="DiskBill"; Width=1120; Height=820; MinWidth=910; MinHeight=650;
            MaxWidth=SystemParameters.VirtualScreenWidth;
            Height=Math.Min(Height,SystemParameters.WorkArea.Height-20);
            Width=Math.Min(Width,SystemParameters.WorkArea.Width-20);
        }
    }
    internal static class Sizing
    {
        internal static T WithHeight<T>(this T item,double h) where T:FrameworkElement
        { item.Height=h; return item; }
    }
}
