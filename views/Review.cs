using System;
using System.Windows;
using System.Windows.Controls;
using static Vovania.Deck.Ui;

namespace Vovania.Deck
{
    internal static class Review
    {
        internal static TextBox Viewer(string text)
        {
            var details=Entry(text);details.IsReadOnly=true;details.AcceptsReturn=true;
            details.TextWrapping=TextWrapping.Wrap;details.FontSize=13;
            details.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;details.VerticalContentAlignment=VerticalAlignment.Top;
            details.Padding=new Thickness(12);return details;
        }
        internal static bool Confirm(FrameworkElement owner,string title,string actions,string warning,string affirmative){
            var w=Dialog(owner,title,645,Math.Min(620,SystemParameters.WorkArea.Height*.88));
            var area=new DockPanel{LastChildFill=true,Margin=new Thickness(20)};
            var line=Stack(Text(title,22,Title,true,8),Text("Review the assignments and arguments. Only use layouts you trust. Saving does not launch apps.",14,Muted,false,12));
            DockPanel.SetDock(line,Dock.Top);area.Children.Add(line);
            var no=Btn("Cancel",()=>w.DialogResult=false);no.IsCancel=true;
            var yes=Btn(affirmative,()=>w.DialogResult=true,true);
            var buttons=Row(yes,no);buttons.Margin=M(0,12,0,0);
            DockPanel.SetDock(buttons,Dock.Bottom);area.Children.Add(buttons);
            var info=warning.Trim()+"\r\n\r\n"+actions;
            area.Children.Add(Viewer(info.Trim()));w.Content=area;return w.ShowDialog()==true;
        }
    }
}
