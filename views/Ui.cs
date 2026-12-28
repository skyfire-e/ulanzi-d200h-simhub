using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Automation;
using Microsoft.Win32;

namespace Vovania.Deck
{
    // All visuals are local WPF objects. Nothing is put into SimHub's
    // application resources, and no markup is read from the imported files.
    internal static class Ui
    {
        static Brush Paint(string hex){
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+hex));b.Freeze();return b;
        }
        internal static readonly Brush Base=Paint("101417"),Surface=Paint("191F23"),Field=Paint("0F1418"),
            Raised=Paint("263036"),Line=Paint("374349"),Title=Paint("F3F6F7"),Muted=Paint("B2C0C7"),
            Dim=Paint("93A6B0"),Accent=Paint("DFF871"),Ink=Paint("152414"),Warm=Paint("FFD291"),
            Bad=Paint("FFAE9B"),Black=Paint("040608"),Live=Paint("91E8DA");
        internal static readonly FontFamily Face=new FontFamily("Segoe UI");
        internal static Thickness M(double left=0,double top=0,double right=0,double bottom=0)=>new Thickness(left,top,right,bottom);
        internal static TextBlock Text(string text,double size=14,Brush color=null,bool bold=false,double after=0){
            return new TextBlock{Text=text??"",FontFamily=Face,FontSize=size,Foreground=color??Title,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,
                Margin=M(0,0,0,after),VerticalAlignment=VerticalAlignment.Center};
        }
        internal static TextBlock Section(string text)=>Text(text,12,Muted,true,7);
        internal static StackPanel Stack(params UIElement[] elements){
            var p=new StackPanel();
            foreach(var e in elements)if(e!=null)p.Children.Add(e);
            return p;
        }
        internal static WrapPanel Row(params UIElement[] elements){
            var row=new WrapPanel();
            foreach(var e in elements)if(e!=null)row.Children.Add(e);
            return row;
        }
        internal static Border Card(UIElement content,double padding=16){
            return new Border{Child=content,Background=Surface,BorderBrush=Line,BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(12),Padding=new Thickness(padding),Margin=M(0,0,0,12)};
        }
        internal static Border Gap(double height)=>new Border{Height=height};
        internal static Border Divider()=>new Border{Height=1,Background=Line,Margin=M(0,8,0,12)};
        internal static Grid Pair(UIElement first,UIElement second,double secondWidth=0,double gap=12){
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(gap)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=secondWidth==0?GridLength.Auto:new GridLength(secondWidth)});
            Grid.SetColumn(second,2);
            grid.Children.Add(first);grid.Children.Add(second);
            return grid;
        }
        static void Use(FrameworkElementFactory element,DependencyProperty prop,string source){
            element.SetBinding(prop,new Binding(source){RelativeSource=RelativeSource.TemplatedParent,Mode=BindingMode.OneWay});
        }
        static ControlTemplate ButtonLook(){
            var border=new FrameworkElementFactory(typeof(Border),"frame");
            Use(border,Border.BackgroundProperty,"Background");
            Use(border,Border.BorderBrushProperty,"BorderBrush");Use(border,Border.BorderThicknessProperty,"BorderThickness");
            Use(border,Border.PaddingProperty,"Padding");
            border.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            Use(presenter,ContentPresenter.ContentProperty,"Content");
            Use(presenter,FrameworkElement.HorizontalAlignmentProperty,"HorizontalContentAlignment");
            Use(presenter,FrameworkElement.VerticalAlignmentProperty,"VerticalContentAlignment");
            border.AppendChild(presenter);
            var template=new ControlTemplate(typeof(Button)){VisualTree=border};
            var over=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
            over.Setters.Add(new Setter(Border.BorderBrushProperty,Live,"frame"));
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};
            focus.Setters.Add(new Setter(Border.BorderBrushProperty,Title,"frame"));
            var down=new Trigger{Property=ButtonBase.IsPressedProperty,Value=true};
            down.Setters.Add(new Setter(UIElement.OpacityProperty,0.64,"frame"));
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty,0.42,"frame"));
            template.Triggers.Add(over);template.Triggers.Add(focus);template.Triggers.Add(down);template.Triggers.Add(disabled);
            return template;
        }
        [ThreadStatic] static ControlTemplate buttons;
        internal static Button Btn(string title,Action click,bool primary=false,string tip=null){
            var b=new Button{Content=title,MinHeight=32,Padding=M(11,5,11,5),Margin=M(0,0,6,6),FontFamily=Face,
                FontWeight=FontWeights.SemiBold,FontSize=13,Cursor=Cursors.Hand,
                HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
                BorderThickness=new Thickness(1),Style=new Style(typeof(Button)),Template=buttons??(buttons=ButtonLook())};
            Selected(b,primary);
            if(!string.IsNullOrEmpty(title))AutomationProperties.SetName(b,title);
            if(!string.IsNullOrEmpty(tip))b.ToolTip=tip;
            if(click!=null)b.Click+=(s,e)=>Run(b,click);
            return b;
        }
        internal static void Selected(Button b,bool picked){
            b.Background=picked?Accent:Raised;b.Foreground=picked?Ink:Title;b.BorderBrush=picked?Accent:Line;
        }
        internal static TextBox Entry(string value,Action<string> changed=null,int max=32760){
            var t=new TextBox{Text=value??"",Background=Field,Foreground=Title,CaretBrush=Accent,BorderBrush=Line,
                BorderThickness=new Thickness(1),FontFamily=Face,FontSize=14,SelectionBrush=Live,MaxLength=max,
                Padding=M(7,5,7,5),MinHeight=33,VerticalContentAlignment=VerticalAlignment.Center,Margin=M(0,0,0,6),
                HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,Style=new Style(typeof(TextBox))};
            if(changed!=null)t.TextChanged+=(s,e)=>changed(t.Text);
            return t;
        }
        internal static CheckBox Toggle(string title,bool initial,Action<bool> changed){
            var t=new CheckBox{IsChecked=initial,Content=Text(title,13),Foreground=Title,FontFamily=Face,FontSize=13,
                VerticalContentAlignment=VerticalAlignment.Center,Style=new Style(typeof(CheckBox)),Cursor=Cursors.Hand,
                Margin=M(0,4,0,6),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            if(changed!=null)t.Click+=(s,e)=>Run(t,()=>changed(t.IsChecked==true));
            return t;
        }
        internal static ScrollViewer Scroll(UIElement content,bool sideways=false){
            return new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=sideways?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled,
                CanContentScroll=false,Focusable=false};
        }
        internal static string ErrorText(Exception ex)=>ex is InvalidDataException?ex.Message:ex.GetBaseException().Message;
        internal static void Run(FrameworkElement view,Action action){
            try{action();}catch(Exception ex){Alert(view,ErrorText(ex));}
        }
        internal static MessageBoxResult Message(FrameworkElement view,string text,MessageBoxButton buttons,MessageBoxImage icon){
            var owner=Window.GetWindow(view);
            var def=buttons==MessageBoxButton.YesNo?MessageBoxResult.No:MessageBoxResult.OK;
            return owner!=null&&owner.IsVisible?MessageBox.Show(owner,text,Files.SetupName,buttons,icon,def):
                MessageBox.Show(text,Files.SetupName,buttons,icon,def);
        }
        internal static void Alert(FrameworkElement view,string text)=>Message(view,text,MessageBoxButton.OK,MessageBoxImage.Warning);
        internal static bool Ask(FrameworkElement view,string text)=>Message(view,text,MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
        internal static Window Dialog(FrameworkElement view,string title,double width,double height=0){
            var dialog=new Window{Title=title,Width=width,Background=Base,Foreground=Title,FontFamily=Face,FontSize=14,
                ResizeMode=height>0?ResizeMode.CanResize:ResizeMode.NoResize,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,UseLayoutRounding=true};
            var owner=Window.GetWindow(view);
            if(owner!=null&&owner.IsVisible)dialog.Owner=owner;
            else dialog.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            if(height>0){dialog.Height=height;dialog.MinHeight=320;dialog.MinWidth=390;}
            else dialog.SizeToContent=SizeToContent.Height;
            return dialog;
        }
        internal static string Prompt(FrameworkElement view,string title,string initial){
            var w=Dialog(view,title,400);
            var name=Entry(initial,null,100);
            var yes=Btn("Done",()=>{if(!string.IsNullOrWhiteSpace(name.Text))w.DialogResult=true;},true);
            yes.IsDefault=true;
            var no=Btn("Cancel",()=>w.DialogResult=false);no.IsCancel=true;
            var body=Stack(Text(title,19,Title,true,12),name,Gap(8),Row(yes,no));body.Margin=new Thickness(22);w.Content=body;
            w.Loaded+=(s,e)=>{name.Focus();name.SelectAll();};
            return w.ShowDialog()==true?name.Text.Trim():null;
        }
        internal static string Pick(FrameworkElement view,string title,string filter,bool shortcuts=false){
            var d=new OpenFileDialog{Title=title,Filter=filter,CheckFileExists=true,Multiselect=false,
                DereferenceLinks=!shortcuts,RestoreDirectory=true};
            return d.ShowDialog(Window.GetWindow(view))==true?d.FileName:null;
        }
        internal const string LayoutFilter="Ulanzi or D200H layout|*.ulanziDeckProfile;*.json;*.zip|All files|*.*";
        internal const string AppFilter="App or shortcut|*.exe;*.lnk";
        internal const string ImageFilter="Image|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tiff;*.tif";
        internal static string PickFolder(){
            using(var d=new System.Windows.Forms.FolderBrowserDialog{Description="Choose a profile folder ending in .ulanziProfile",ShowNewFolderButton=false}){
                return d.ShowDialog()==System.Windows.Forms.DialogResult.OK?d.SelectedPath:null;
            }
        }
        internal static void Menu(FrameworkElement anchor,IEnumerable<KeyValuePair<string,Action>> items){
            var menu=new ContextMenu{PlacementTarget=anchor,Placement=PlacementMode.Bottom,MaxHeight=460,
                Foreground=Brushes.Black,Background=Brushes.White,Style=new Style(typeof(ContextMenu)),FontFamily=Face,FontSize=14};
            foreach(var item in items){
                var choice=item;
                var header=Text(item.Key,14,Brushes.Black);
                header.MaxWidth=Math.Min(540,SystemParameters.WorkArea.Width*.74);
                var m=new MenuItem{Header=header,Background=Brushes.White,Foreground=Brushes.Black,
                    Padding=M(9,5,12,5),Style=new Style(typeof(MenuItem))};
                m.Click+=(s,e)=>Run(anchor,choice.Value);
                menu.Items.Add(m);
            }
            menu.IsOpen=true;
        }
        internal static KeyValuePair<string,Action> Choice(string name,Action callback)=>new KeyValuePair<string,Action>(name,callback);
        internal static Button Dropdown(string title,Func<IEnumerable<KeyValuePair<string,Action>>> choices,bool primary=false){
            Button b=null;
            b=Btn(title+"  ▾",()=>Menu(b,choices()),primary);return b;
        }
        internal static Image Icon(string png,double side){
            return new Image{Source=Artwork.Preview(png),Width=side,Height=side,Stretch=Stretch.Uniform};
        }
        internal static UIElement Header(string title,string subtitle){
            var img=new Image{Source=Artwork.Decode(Files.Resource("Logo.png"),92),Width=42,Height=42,Margin=M(0,0,13,0)};
            var line=new DockPanel{LastChildFill=true};
            DockPanel.SetDock(img,Dock.Left);line.Children.Add(img);
            line.Children.Add(Stack(Text(title,22,Title,true),Text(subtitle,13,Muted)));
            return line;
        }
        internal static string Summary(Layout model)=>model.Pages.Count+" pages   ·   "+model.Used+" of "+model.Pages.Count*13+" buttons   ·   "+model.Icons+" icons   ·   "+model.Hotkeys+" shortcuts";
    }
}
