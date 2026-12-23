using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SideNotes
{
    internal sealed class QuickPeek
    {
        private readonly ItemsControl items;
        private readonly TextBlock empty;
        private readonly TextBlock status;

        internal readonly PassiveWindow Surface;
        internal event Action OpenRequested;
        internal event Action NewRequested;

        internal QuickPeek(Func<Snippet, IntPtr, bool> copy)
        {
            FrameworkElement content = Program.LoadXaml<FrameworkElement>("QuickPeek.xaml");
            Surface = new PassiveWindow("侧签常用条目", content);
            items = (ItemsControl)content.FindName("QuickItems");
            empty = (TextBlock)content.FindName("EmptyText");
            status = (TextBlock)content.FindName("QuickStatus");
            ((Button)content.FindName("OpenButton")).Click += delegate { OpenRequested(); };
            ((Button)content.FindName("NewButton")).Click += delegate { NewRequested(); };
            items.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs args)
            {
                Button button = args.OriginalSource as Button;
                Snippet item = button == null ? null : button.DataContext as Snippet;
                if (item == null)
                    return;
                bool copied = copy(item, Surface.Handle);
                status.Foreground = (Brush)content.FindResource(copied ? "AccentBrush" : "DangerBrush");
                status.Text = copied ? "已复制 · " + item.Title : "无法访问剪贴板，请重试。";
            }));
        }

        internal double Prepare(IList<Snippet> entries)
        {
            if (!ReferenceEquals(items.ItemsSource, entries))
                items.ItemsSource = entries;
            empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            status.Foreground = (Brush)Surface.Content.FindResource("SecondaryBrush");
            status.Text = entries.Count > 0 ? "点击条目复制" : "点击加号新建";
            return 70 + 39 * Math.Max(1, entries.Count);
        }
    }
}
