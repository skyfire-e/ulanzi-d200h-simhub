using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Automation;
using static Vovania.Deck.Ui;

namespace Vovania.Deck
{
    internal sealed class Board : Border
    {
        readonly Grid keys=new Grid();
        readonly Button[] tiles=new Button[13];
        readonly TextBlock mini;
        readonly Border monitor;
        readonly TextBlock[] labels=new TextBlock[13];
        readonly Action<int> pick;
        readonly Action<int,int> swap;
        Layout document;
        Sheet page;
        int selected=-1,flash=-1,pending=-1,dragging=-1;
        Point anchor;
        string token;
        internal Board(Action<int> onPick,Action<int,int> onSwap=null)
        {
            pick=onPick;swap=onSwap;
            Child=keys;Background=Raised;CornerRadius=new CornerRadius(18);
            BorderBrush=Line;BorderThickness=new Thickness(1);
            Padding=new Thickness(10);
            SnapsToDevicePixels=true;
            for(int i=0;i<5;i++)keys.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            for(int i=0;i<3;i++)keys.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
            for(int i=0;i<13;i++){
                int slot=i;
                var b=Btn("",()=>pick?.Invoke(slot));
                b.Background=Black;b.Padding=new Thickness(2);b.Margin=new Thickness(3);
                b.MinHeight=0;b.BorderThickness=new Thickness(2);
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.VerticalContentAlignment=VerticalAlignment.Stretch;
                Grid.SetColumn(b,i%5);Grid.SetRow(b,i/5);
                keys.Children.Add(b);tiles[i]=b;
                if(swap!=null)EnableMove(b,i);
            }
            mini=Text("00:00",26,Title,true);mini.TextAlignment=TextAlignment.Center;
            monitor=new Border{Background=Field,CornerRadius=new CornerRadius(9),Margin=new Thickness(3),
                BorderThickness=new Thickness(2),BorderBrush=Field,
                Padding=new Thickness(10),Child=new Viewbox{Child=mini,Stretch=Stretch.Uniform,StretchDirection=System.Windows.Controls.StretchDirection.DownOnly}};
            Grid.SetRow(monitor,2);Grid.SetColumn(monitor,3);Grid.SetColumnSpan(monitor,2);
            keys.Children.Add(monitor);
            SizeChanged+=(s,e)=>{if(e.WidthChanged)keys.Height=Math.Max(132,(e.NewSize.Width-22)*0.60);};
        }
        void EnableMove(Button b,int index)
        {
            b.AllowDrop=true;
            b.PreviewMouseLeftButtonDown+=(s,e)=>{pending=index;anchor=e.GetPosition(this);};
            b.PreviewMouseLeftButtonUp+=(s,e)=>pending=-1;
            b.PreviewMouseMove+=(s,e)=>{
                if(e.LeftButton!=MouseButtonState.Pressed||pending!=index||dragging>=0)return;
                var here=e.GetPosition(this);
                if((here-anchor).Length<Math.Max(5,SystemParameters.MinimumHorizontalDragDistance))return;
                dragging=index;pending=-1;token=Guid.NewGuid().ToString("N");
                try{
                    b.ReleaseMouseCapture();
                    DragDrop.DoDragDrop(b,new DataObject(DataFormats.UnicodeText,token),DragDropEffects.Move);
                }catch(Exception ex){Alert(this,ex.Message);}
                finally{dragging=-1;token=null;}
            };
            b.DragOver+=(s,e)=>{e.Effects=dragging>=0&&dragging!=index?DragDropEffects.Move:DragDropEffects.None;e.Handled=true;};
            b.Drop+=(s,e)=>{
                e.Handled=true;
                if(dragging<0||dragging==index||token==null)return;
                if(e.Data.GetData(DataFormats.UnicodeText,false) as string!=token)return;
                int from=dragging;Run(this,()=>swap(from,index));
            };
        }
        internal void Display(Layout layout,Sheet current,int slot){
            document=layout;page=current;
            for(int i=0;i<13;i++)Update(i);
            Select(slot);Clock();
        }
        internal void Update(int slot){
            var k=page.Keys[slot];
            var surface=new Grid{ClipToBounds=true};
            bool icon=!String.IsNullOrEmpty(k.Icon);
            if(icon){
                var src=Artwork.Preview(k.Icon);
                if(src!=null)surface.Children.Add(new Image{Source=src,Stretch=Stretch.Uniform});
            }
            var label=Text("",icon?12:14,Title,true);
            label.TextAlignment=TextAlignment.Center;label.TextTrimming=TextTrimming.CharacterEllipsis;
            label.Padding=M(2,1,2,2);
            if(icon){label.VerticalAlignment=VerticalAlignment.Bottom;label.Background=new SolidColorBrush(Color.FromArgb(148,0,0,0));}
            labels[slot]=label;surface.Children.Add(label);
            tiles[slot].Content=surface;
            Caption(slot);
        }
        internal void Caption(int slot){
            var k=page.Keys[slot];
            var text=labels[slot];
            text.Text=k.Empty?"＋":k.PanelCaption;
            text.Foreground=k.Empty?Line:Title;text.Visibility=text.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            string description="Button "+(slot+1)+" · "+(k.Steps.Count>0?
                string.Join("  →  ",k.Steps.Take(10).Select(op=>Files.Clip(op.Title(document),64))):"no action");
            if(k.Confirm)description+=" · Hold 0.8 s, then release";
            tiles[slot].ToolTip=description;
            AutomationProperties.SetName(tiles[slot],description);
        }
        internal void Clock(){
            bool stats=page!=null&&page.Mini=="stats";
            mini.Text=stats?"CPU   RAM   GPU":DateTime.Now.ToString("HH:mm");
            mini.FontSize=stats?17:28;mini.Foreground=stats?Live:Title;
            var destination=document?.Find(page?.WidePage);
            monitor.ToolTip=destination==null?"Wide display · no page switch":"Press on the D200H to open "+destination.Name;
        }
        internal void Flash(int slot){if(slot==flash)return;flash=slot;Select(selected);}
        internal void Select(int slot){
            selected=slot;
            monitor.BorderBrush=flash==Wire.WideSlot?Live:Field;
            for(int i=0;i<13;i++){
                tiles[i].BorderBrush=i==flash?Live:i==slot?Accent:Black;
                tiles[i].Background=i==flash?Live:Black;
            }
        }
    }
}
