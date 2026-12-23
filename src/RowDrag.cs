using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SideNotes
{
    internal sealed class RowDrag
    {
        private readonly Window window;
        private readonly ListBox items;
        private readonly RadioButton commands;
        private readonly RadioButton texts;
        private readonly Border line;
        private readonly Canvas feedback;
        private readonly Action<Snippet, Snippet, bool> move;
        private readonly Action<Snippet, bool> changeKind;
        private readonly DispatcherTimer scrollTimer;
        private ScrollViewer scroller;
        private Snippet source;
        private Snippet target;
        private RadioButton category;
        private Point start;
        private Cursor previousCursor;
        private bool dragging;
        private bool after;
        private int scrollDirection;

        internal RowDrag(Window window, ListBox items, RadioButton commands, RadioButton texts, Border line,
            Action<Snippet, Snippet, bool> move, Action<Snippet, bool> changeKind)
        {
            this.window = window;
            this.items = items;
            this.commands = commands;
            this.texts = texts;
            this.line = line;
            feedback = (Canvas)line.Parent;
            this.move = move;
            this.changeKind = changeKind;

            scrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            scrollTimer.Tick += Scroll;
            window.PreviewMouseLeftButtonDown += Press;
            window.PreviewMouseMove += MovePointer;
            window.PreviewMouseLeftButtonUp += Release;
            window.Deactivated += delegate { Cancel(); };
            window.IsVisibleChanged += delegate { if (!window.IsVisible) Cancel(); };
            items.IsVisibleChanged += delegate { if (!items.IsVisible) Cancel(); };
            window.LostMouseCapture += delegate { if (Mouse.Captured != window) Cancel(); };
        }

        private void Press(object sender, MouseButtonEventArgs args)
        {
            FrameworkElement handle = args.OriginalSource as FrameworkElement;
            if (handle == null || handle.Name != "DragHandle")
                return;
            SnippetRow row = handle.DataContext as SnippetRow;
            if (row == null || !Mouse.Capture(window, CaptureMode.SubTree))
                return;
            source = row.Entry;
            start = args.GetPosition(window);
            args.Handled = true;
        }

        private void MovePointer(object sender, MouseEventArgs args)
        {
            if (source == null)
                return;
            if (args.LeftButton != MouseButtonState.Pressed)
            {
                Cancel();
                return;
            }

            Point position = args.GetPosition(window);
            if (!dragging)
            {
                if (Math.Abs(position.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(position.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
                    return;
                dragging = true;
                previousCursor = Mouse.OverrideCursor;
                if (scroller == null)
                    scroller = FindScroller(items);
            }
            UpdateTarget(position);
            args.Handled = true;
        }

        private void Release(object sender, MouseButtonEventArgs args)
        {
            if (source == null)
                return;
            if (dragging)
                UpdateTarget(args.GetPosition(window));

            Snippet entry = source;
            Snippet destination = target;
            RadioButton destinationCategory = category;
            bool insertAfter = after;
            Cancel();
            args.Handled = true;

            if (destinationCategory != null)
                changeKind(entry, destinationCategory == commands);
            else if (destination != null)
                move(entry, destination, insertAfter);
        }

        internal bool Cancel()
        {
            if (source == null)
                return false;
            source = null;
            target = null;
            SetCategory(null);
            line.Visibility = Visibility.Collapsed;
            SetScrollDirection(0);
            if (dragging)
                Mouse.OverrideCursor = previousCursor;
            dragging = false;
            if (Mouse.Captured == window)
                Mouse.Capture(null);
            return true;
        }

        private void UpdateTarget(Point position)
        {
            RadioButton destination = null;
            if (!source.IsCommand && Contains(commands, window.TranslatePoint(position, commands)))
                destination = commands;
            else if (source.IsCommand && Contains(texts, window.TranslatePoint(position, texts)))
                destination = texts;
            SetCategory(destination);

            Point listPosition = window.TranslatePoint(position, items);
            bool inList = destination == null && Contains(items, listPosition);
            ListBoxItem container = inList ? FindRow(position) : null;
            SnippetRow row = container == null ? null : container.Content as SnippetRow;
            target = row != null && row.Entry != source && row.Entry.IsPinned == source.IsPinned ? row.Entry : null;
            if (target == null)
                line.Visibility = Visibility.Collapsed;
            else
            {
                after = window.TranslatePoint(position, container).Y >= container.ActualHeight / 2;
                Point origin = container.TranslatePoint(new Point(), feedback);
                double y = after ? origin.Y + container.ActualHeight - line.Height : origin.Y;
                Canvas.SetTop(line, Math.Max(0, Math.Min(feedback.ActualHeight - line.Height, y)));
                Canvas.SetLeft(line, origin.X);
                line.Width = container.ActualWidth;
                line.Visibility = Visibility.Visible;
            }

            Cursor cursor = destination != null || target != null ? Cursors.SizeAll : Cursors.No;
            if (Mouse.OverrideCursor != cursor)
                Mouse.OverrideCursor = cursor;

            int direction = 0;
            if (inList && scroller != null)
            {
                if (listPosition.Y < 28 && scroller.VerticalOffset > 0)
                    direction = -1;
                else if (listPosition.Y > items.ActualHeight - 28 && scroller.VerticalOffset < scroller.ScrollableHeight)
                    direction = 1;
            }
            SetScrollDirection(direction);
        }

        private ListBoxItem FindRow(Point position)
        {
            DependencyObject hit = window.InputHitTest(position) as DependencyObject;
            ListBoxItem row = hit == null ? null : ItemsControl.ContainerFromElement(items, hit) as ListBoxItem;
            if (row != null || items.Items.Count == 0)
                return row;

            ListBoxItem last = items.ItemContainerGenerator.ContainerFromIndex(items.Items.Count - 1) as ListBoxItem;
            return last != null && window.TranslatePoint(position, last).Y >= last.ActualHeight ? last : null;
        }

        private void SetCategory(RadioButton value)
        {
            if (category == value)
                return;
            if (category != null)
                category.Tag = null;
            category = value;
            if (category != null)
                category.Tag = "DropTarget";
        }

        private void SetScrollDirection(int direction)
        {
            if (scrollDirection == direction)
                return;
            scrollDirection = direction;
            if (direction == 0)
                scrollTimer.Stop();
            else
                scrollTimer.Start();
        }

        private void Scroll(object sender, EventArgs args)
        {
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + scrollDirection * 24);
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (dragging)
                    UpdateTarget(Mouse.GetPosition(window));
            }));
        }

        private static bool Contains(FrameworkElement element, Point point)
        {
            return point.X >= 0 && point.X < element.ActualWidth && point.Y >= 0 && point.Y < element.ActualHeight;
        }

        private static ScrollViewer FindScroller(DependencyObject element)
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(element, index);
                ScrollViewer result = child as ScrollViewer ?? FindScroller(child);
                if (result != null)
                    return result;
            }
            return null;
        }

    }
}
