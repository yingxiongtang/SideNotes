using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace SideNotes
{
    internal sealed class Panel
    {
        private readonly LibraryStore store;
        private Library library;
        private readonly TextBox search;
        private readonly TextBlock searchHint;
        private readonly Button clearSearch;
        private readonly RadioButton allFilter;
        private readonly RadioButton commandFilter;
        private readonly RadioButton textFilter;
        private readonly ListBox items;
        private readonly RowDrag rowDrag;
        private readonly TextBlock resultCount;
        private readonly FrameworkElement emptyState;
        private readonly TextBlock emptyTitle;
        private readonly TextBlock emptyHint;
        private readonly FrameworkElement libraryView;
        private readonly FrameworkElement editorView;
        private readonly TextBox title;
        private readonly TextBox body;
        private readonly TextBlock titleHint;
        private readonly RadioButton commandKind;
        private readonly RadioButton textKind;
        private readonly Button pin;
        private readonly Button collapse;
        private readonly Button settingsButton;
        private readonly FrameworkElement settings;
        private readonly Button dockTopOption;
        private readonly Button dockLeftOption;
        private readonly Button dockRightOption;
        private readonly Button density;
        private readonly FrameworkElement confirmation;
        private readonly Button keepButton;
        private readonly Button confirmButton;
        private readonly TextBlock status;
        private readonly DispatcherTimer statusTimer;
        private string shortcutHint;
        private List<SnippetRow> rows;
        private List<Snippet> common;
        private SnippetRow inline;
        private bool focusTitle;
        private bool initialCommand;
        private bool creating;
        private bool usageDirty;
        private Action pendingConfirmation;
        private IInputElement focusBeforeConfirmation;

        internal readonly Window Window;
        internal event Action CollapseRequested;
        internal event Action PlacementChanged;
        internal event Action ExitRequested;

        internal Panel(LibraryStore store, Library initialLibrary)
        {
            this.store = store;
            library = initialLibrary;
            Window = Program.LoadXaml<Window>("Panel.xaml");
            search = Find<TextBox>("SearchBox");
            searchHint = Find<TextBlock>("SearchHint");
            clearSearch = Find<Button>("ClearSearchButton");
            allFilter = Find<RadioButton>("AllFilter");
            commandFilter = Find<RadioButton>("CommandFilter");
            textFilter = Find<RadioButton>("TextFilter");
            items = Find<ListBox>("ItemsList");
            resultCount = Find<TextBlock>("ResultCount");
            emptyState = Find<FrameworkElement>("EmptyState");
            emptyTitle = Find<TextBlock>("EmptyTitle");
            emptyHint = Find<TextBlock>("EmptyHint");
            libraryView = Find<FrameworkElement>("LibraryView");
            editorView = Find<FrameworkElement>("EditorView");
            title = Find<TextBox>("TitleBox");
            titleHint = Find<TextBlock>("TitleHint");
            body = Find<TextBox>("BodyBox");
            commandKind = Find<RadioButton>("CommandKind");
            textKind = Find<RadioButton>("TextKind");
            pin = Find<Button>("PinButton");
            collapse = Find<Button>("CollapseButton");
            settingsButton = Find<Button>("SettingsButton");
            settings = Find<FrameworkElement>("SettingsOverlay");
            dockTopOption = Find<Button>("DockTopOption");
            dockLeftOption = Find<Button>("DockLeftOption");
            dockRightOption = Find<Button>("DockRightOption");
            density = Find<Button>("DensityButton");
            confirmation = Find<FrameworkElement>("ConfirmationView");
            keepButton = Find<Button>("KeepButton");
            confirmButton = Find<Button>("ConfirmButton");
            status = Find<TextBlock>("StatusText");

            statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            statusTimer.Tick += delegate { ResetStatus(); };

            search.TextChanged += delegate { RefreshItems(); };
            clearSearch.Click += delegate { search.Clear(); search.Focus(); };
            allFilter.Checked += delegate { RefreshItems(); };
            commandFilter.Checked += delegate { RefreshItems(); };
            textFilter.Checked += delegate { RefreshItems(); };
            items.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnItemAction));
            rowDrag = new RowDrag(Window, items, commandFilter, textFilter, Find<Border>("DropLine"), MoveEntry, ChangeEntryKind);
            Find<Button>("NewButton").Click += delegate { BeginNew(); };
            density.Click += delegate
            {
                if (Persist(library.Items, summary: !library.Summary))
                    UpdateDensity();
            };

            title.TextChanged += delegate { titleHint.Visibility = ShowWhen(title.Text.Length == 0); };
            commandKind.Checked += delegate { UpdateEditorFont(); };
            textKind.Checked += delegate { UpdateEditorFont(); };
            Find<Button>("SaveButton").Click += delegate { SaveNew(); };
            Find<Button>("CancelButton").Click += delegate { CancelNew(); };

            pin.Click += delegate { TogglePin(); };
            collapse.Click += delegate { CollapseRequested(); };
            settingsButton.Click += delegate { ToggleSettings(); };
            Find<FrameworkElement>("SettingsBackdrop").MouseLeftButtonDown += delegate { CloseSettings(true); };
            dockTopOption.Click += delegate { ChangePosition(DockPosition.Top); };
            dockLeftOption.Click += delegate { ChangePosition(DockPosition.Left); };
            dockRightOption.Click += delegate { ChangePosition(DockPosition.Right); };
            Find<Button>("ExitOption").Click += delegate { CloseSettings(true); ExitRequested(); };
            keepButton.Click += delegate { FinishConfirmation(false); };
            confirmButton.Click += delegate { FinishConfirmation(true); };
            Window.Deactivated += delegate
            {
                Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (!Window.IsVisible || Window.IsActive || Confirming)
                        return;
                    CloseSettings(false);
                    if (!library.Pinned)
                        CollapseRequested();
                }));
            };
            Window.PreviewKeyDown += OnKeyDown;
            Window.GotKeyboardFocus += delegate(object sender, KeyboardFocusChangedEventArgs args)
            {
                TextBox input = args.NewFocus as TextBox;
                if (input != null && inline != null && input.DataContext == inline)
                    focusTitle = input.Name == "InlineTitleBox";
            };

            RebuildRows();
            RefreshItems();
            UpdateDensity();
            UpdatePlacementControls();
            UpdatePinControl();
        }

        internal DockPosition Position { get { return library.Position; } }
        internal bool Confirming { get { return pendingConfirmation != null; } }
        internal bool HasDraft { get { return HasNewDraft || (inline != null && inline.HasDraft); } }

        private bool HasNewDraft
        {
            get { return creating && (title.Text.Length != 0 || body.Text.Length != 0 || (commandKind.IsChecked == true) != initialCommand); }
        }

        internal void InitializeStatus(bool hotkeyAvailable, bool recovered)
        {
            shortcutHint = hotkeyAvailable ? "拖动排序 · 点标题或正文编辑 · Ctrl + Alt + J" : "拖动排序 · 点标题或正文编辑";
            ResetStatus();
            if (recovered)
                ShowStatus("已从上次保存的备份载入。", false, true);
        }

        internal void FocusInput()
        {
            if (creating)
            {
                if (!editorView.IsKeyboardFocusWithin)
                    body.Focus();
            }
            else if (inline != null)
                FocusInline(false);
            else
                search.Focus();
        }

        internal void StopTransientStatus()
        {
            if (statusTimer.IsEnabled)
                ResetStatus();
        }

        internal IList<Snippet> CommonEntries()
        {
            if (common == null)
            {
                common = library.Items.TakeWhile(item => item.IsPinned)
                    .Concat(library.Items.Where(item => !item.IsPinned).OrderByDescending(item => item.Copies))
                    .Take(6).ToList();
            }
            return common;
        }

        internal bool TryCopy(Snippet item, IntPtr handle)
        {
            if (!ClipboardText.TryCopy(handle, item.Body))
                return false;
            if (item.Copies < int.MaxValue)
            {
                item.Copies++;
                usageDirty = true;
                common = null;
            }
            return true;
        }

        internal void FlushUsage()
        {
            if (usageDirty)
                WriteLibrary(library, false, false);
        }

        internal void ConfirmExit(Action exit)
        {
            RequestConfirmation("放弃尚未保存的编辑并退出侧签？", "退出", exit);
        }

        internal void CloseSettings(bool focusButton)
        {
            if (settings.Visibility == Visibility.Visible)
            {
                settings.Visibility = Visibility.Collapsed;
                if (focusButton)
                    settingsButton.Focus();
            }
        }

        private void RebuildRows()
        {
            rows = library.Items.Select(item => inline != null && inline.Entry == item ? inline : new SnippetRow(item)).ToList();
        }

        private void RefreshItems()
        {
            string query = search.Text.Trim();
            List<SnippetRow> matching = rows.Where(row => row == inline || Matches(row.Entry, query)).ToList();
            items.ItemsSource = matching;
            resultCount.Text = matching.Count + " 条";
            searchHint.Visibility = ShowWhen(search.Text.Length == 0);
            clearSearch.Visibility = ShowWhen(search.Text.Length != 0);
            emptyState.Visibility = ShowWhen(matching.Count == 0);
            bool hasItems = library.Items.Count > 0;
            emptyTitle.Text = hasItems ? "没有匹配的条目" : "还没有条目";
            emptyHint.Text = hasItems ? "换个关键词，或选择「全部」。" : "点击「新建」记下第一个命令或文本。";
        }

        private bool Matches(Snippet item, string query)
        {
            if ((commandFilter.IsChecked == true && !item.IsCommand) || (textFilter.IsChecked == true && item.IsCommand))
                return false;
            return query.Length == 0 || item.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.Body.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OnItemAction(object sender, RoutedEventArgs args)
        {
            Button button = args.OriginalSource as Button;
            SnippetRow row = button == null ? null : button.DataContext as SnippetRow;
            if (row == null)
                return;
            switch (button.Tag as string)
            {
                case "EditTitle": BeginInline(row, true); break;
                case "EditBody": BeginInline(row, false); break;
                case "EntryKind": ChangeEntryKind(row.Entry, !row.Entry.IsCommand); break;
                case "EntryPin": ToggleEntryPin(row.Entry); break;
                case "Copy": Copy(row.Entry); break;
                case "InlineKind": row.DraftIsCommand = !row.DraftIsCommand; break;
                case "InlineSave": SaveInline(); break;
                case "InlineCancel": CancelInline(); break;
                case "InlineDelete": DeleteInline(); break;
            }
        }

        private void ChangeEntryKind(Snippet entry, bool isCommand)
        {
            int index = library.Items.IndexOf(entry);
            if (index < 0 || entry.IsCommand == isCommand)
                return;

            Snippet updatedEntry = entry.Clone();
            updatedEntry.IsCommand = isCommand;
            List<Snippet> updated = new List<Snippet>(library.Items);
            updated[index] = updatedEntry;
            if (ApplyListChange(updated))
            {
                FocusRowControl(rows[index], "EntryKindButton");
                ShowStatus(isCommand ? "已移到命令" : "已移到文本");
            }
        }

        private void ToggleEntryPin(Snippet entry)
        {
            Snippet updatedEntry = entry.Clone();
            updatedEntry.IsPinned = !entry.IsPinned;
            List<Snippet> updated = new List<Snippet>(library.Items);
            if (!updated.Remove(entry))
                return;

            int index = updatedEntry.IsPinned ? 0 : FirstRegularIndex(updated);
            updated.Insert(index, updatedEntry);
            if (ApplyListChange(updated))
            {
                FocusRowControl(rows[index], "EntryPinButton");
                ShowStatus(updatedEntry.IsPinned ? "条目已置顶" : "已取消条目置顶");
            }
        }

        private void MoveEntry(Snippet entry, Snippet target, bool after)
        {
            if (entry == target || entry.IsPinned != target.IsPinned)
                return;

            int oldIndex = library.Items.IndexOf(entry);
            List<Snippet> updated = new List<Snippet>(library.Items);
            if (!updated.Remove(entry))
                return;
            int targetIndex = updated.IndexOf(target);
            if (targetIndex < 0)
                return;
            int index = targetIndex + (after ? 1 : 0);
            if (index == oldIndex)
                return;

            updated.Insert(index, entry);
            if (ApplyListChange(updated))
            {
                items.ScrollIntoView(rows[index]);
                ShowStatus("已更新列表顺序");
            }
        }

        private bool ApplyListChange(List<Snippet> updated)
        {
            if (!Persist(updated))
                return false;
            RebuildRows();
            RefreshItems();
            return true;
        }

        private static int FirstRegularIndex(List<Snippet> entries)
        {
            int index = entries.FindIndex(item => !item.IsPinned);
            return index < 0 ? entries.Count : index;
        }

        private void Copy(Snippet item)
        {
            if (TryCopy(item, new WindowInteropHelper(Window).Handle))
                ShowStatus("已复制 · " + item.Title);
            else
                ShowStatus("无法访问剪贴板，请重试。", true);
        }

        internal void BeginNew()
        {
            CloseSettings(false);
            if (creating)
            {
                title.Focus();
                return;
            }

            creating = true;
            initialCommand = commandFilter.IsChecked == true;
            commandKind.IsChecked = initialCommand;
            textKind.IsChecked = !initialCommand;
            UpdateEditorFont();
            resultCount.Visibility = Visibility.Collapsed;
            libraryView.Visibility = Visibility.Collapsed;
            editorView.Visibility = Visibility.Visible;
            ResetStatus();

            title.Focus();
        }

        private void SaveNew()
        {
            if (!creating)
                return;
            if (string.IsNullOrWhiteSpace(body.Text))
            {
                ShowStatus("请填写正文后保存。", true);
                body.Focus();
                return;
            }

            Snippet saved = new Snippet
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = TitleOrFirstLine(title.Text, body.Text),
                Body = body.Text,
                IsCommand = commandKind.IsChecked == true
            };
            List<Snippet> updated = new List<Snippet>(library.Items);
            int index = FirstRegularIndex(updated);
            updated.Insert(index, saved);
            if (!Persist(updated))
                return;

            RebuildRows();
            if (!Matches(saved, search.Text.Trim()))
            {
                allFilter.IsChecked = true;
                search.Clear();
            }
            CloseNew();
            items.ScrollIntoView(rows[index]);
            ShowStatus("已保存 · " + saved.Title);
        }

        private void CancelNew()
        {
            if (HasNewDraft)
                RequestConfirmation("放弃尚未保存的新条目？", "放弃", CloseNew);
            else
                CloseNew();
        }

        private void CloseNew()
        {
            creating = false;
            title.Clear();
            body.Clear();
            editorView.Visibility = Visibility.Collapsed;
            libraryView.Visibility = Visibility.Visible;
            resultCount.Visibility = Visibility.Visible;
            RefreshItems();
            ResetStatus();
            search.Focus();
        }

        private void BeginInline(SnippetRow row, bool editTitle)
        {
            if (inline != null && inline.HasDraft)
            {
                ShowStatus("请先保存或取消当前编辑。");
                FocusInline(false);
                return;
            }

            if (inline != null)
                inline.End();
            inline = row;
            focusTitle = editTitle;
            row.Begin();
            FocusInline(editTitle);
        }

        private void FocusInline(bool selectTitle)
        {
            SnippetRow row = inline;
            if (row == null)
                return;
            FocusRowControl(row, focusTitle ? "InlineTitleBox" : "InlineBodyBox", selectTitle);
        }

        private void FocusRowControl(SnippetRow row, string name, bool selectText = false)
        {
            if (!items.Items.Contains(row))
            {
                search.Focus();
                return;
            }

            items.ScrollIntoView(row);
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (!Window.IsVisible || creating)
                    return;
                DependencyObject container = items.ItemContainerGenerator.ContainerFromItem(row);
                Control control = FindRowControl(container, name);
                if (control == null)
                    return;
                control.Focus();
                TextBox text = control as TextBox;
                if (selectText && text != null)
                    text.SelectAll();
            }));
        }

        private static Control FindRowControl(DependencyObject element, string name)
        {
            if (element == null)
                return null;
            Control control = element as Control;
            if (control != null && control.Name == name)
                return control;

            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            {
                Control child = FindRowControl(VisualTreeHelper.GetChild(element, index), name);
                if (child != null)
                    return child;
            }
            return null;
        }

        private void SaveInline()
        {
            SnippetRow row = inline;
            if (row == null)
                return;
            if (string.IsNullOrWhiteSpace(row.DraftBody))
            {
                ShowStatus("请填写正文后保存。", true);
                focusTitle = false;
                FocusInline(false);
                return;
            }

            Snippet original = row.Entry;
            Snippet saved = original.Clone();
            saved.Title = TitleOrFirstLine(row.DraftTitle, row.DraftBody);
            saved.Body = row.DraftBody;
            saved.IsCommand = row.DraftIsCommand;
            int index = library.Items.IndexOf(original);
            List<Snippet> updated = new List<Snippet>(library.Items);
            updated[index] = saved;
            if (!Persist(updated))
                return;

            EndInline();
            RebuildRows();
            RefreshItems();
            FocusRowControl(rows[index], focusTitle ? "TitleCell" : "BodyCell");
            ShowStatus("已保存 · " + saved.Title);
        }

        private void CancelInline()
        {
            if (inline == null)
                return;
            Action cancel = delegate
            {
                SnippetRow row = EndInline();
                RefreshItems();
                FocusRowControl(row, focusTitle ? "TitleCell" : "BodyCell");
            };
            if (inline.HasDraft)
                RequestConfirmation("放弃尚未保存的修改？", "放弃", cancel);
            else
                cancel();
        }

        private SnippetRow EndInline()
        {
            SnippetRow row = inline;
            inline = null;
            row.End();
            return row;
        }

        private void DeleteInline()
        {
            if (inline == null)
                return;
            Snippet item = inline.Entry;
            RequestConfirmation("删除「" + item.Title + "」？", "删除", delegate
            {
                List<Snippet> remaining = library.Items.Where(entry => entry != item).ToList();
                if (Persist(remaining))
                {
                    EndInline();
                    RebuildRows();
                    RefreshItems();
                    search.Focus();
                    ShowStatus("已删除条目。");
                }
            });
        }

        private static string TitleOrFirstLine(string title, string body)
        {
            string trimmed = title.Trim();
            return trimmed.Length == 0 ? Snippet.TitleFrom(body) : trimmed;
        }

        private void UpdateEditorFont()
        {
            body.FontFamily = (FontFamily)Window.FindResource(commandKind.IsChecked == true ? "CodeFont" : "UiFont");
        }

        private void RequestConfirmation(string message, string buttonText, Action accepted)
        {
            focusBeforeConfirmation = Keyboard.FocusedElement;
            pendingConfirmation = accepted;
            Find<TextBlock>("ConfirmationMessage").Text = message;
            confirmButton.Content = buttonText;
            confirmation.Visibility = Visibility.Visible;
            keepButton.Focus();
        }

        private void FinishConfirmation(bool accepted)
        {
            Action action = pendingConfirmation;
            pendingConfirmation = null;
            confirmation.Visibility = Visibility.Collapsed;
            if (focusBeforeConfirmation != null)
                Keyboard.Focus(focusBeforeConfirmation);
            focusBeforeConfirmation = null;
            if (accepted && action != null)
                action();
        }

        private bool Persist(List<Snippet> values, DockPosition? position = null, bool? pinned = null, bool? summary = null)
        {
            Library updated = new Library
            {
                Items = values,
                Position = position ?? library.Position,
                Pinned = pinned ?? library.Pinned,
                Summary = summary ?? library.Summary
            };
            if (!WriteLibrary(updated, true, true))
                return false;
            if (!ReferenceEquals(values, library.Items))
                common = null;
            library = updated;
            return true;
        }

        private bool WriteLibrary(Library values, bool backup, bool showError)
        {
            try
            {
                store.Save(values, backup);
                usageDirty = false;
                return true;
            }
            catch (IOException exception) { if (showError) ShowSaveError(exception); }
            catch (UnauthorizedAccessException exception) { if (showError) ShowSaveError(exception); }
            catch (SerializationException exception) { if (showError) ShowSaveError(exception); }
            return false;
        }

        private void ShowSaveError(Exception exception)
        {
            ShowStatus("保存失败，请检查数据目录权限或可用空间。", true, true);
            status.ToolTip = exception.Message;
        }

        private void TogglePin()
        {
            if (Persist(library.Items, pinned: !library.Pinned))
            {
                UpdatePinControl();
                ShowStatus(library.Pinned ? "已固定面板" : "失焦时自动收起");
            }
        }

        private void UpdatePinControl()
        {
            pin.Background = library.Pinned ? (Brush)Window.FindResource("AccentSurfaceBrush") : Brushes.Transparent;
            Find<Path>("PinGlyph").Stroke = (Brush)Window.FindResource(library.Pinned ? "AccentBrush" : "SecondaryBrush");
            pin.ToolTip = library.Pinned ? "取消固定" : "固定面板";
            System.Windows.Automation.AutomationProperties.SetName(pin, (string)pin.ToolTip);
        }

        private void ChangePosition(DockPosition position)
        {
            CloseSettings(true);
            if (library.Position != position && Persist(library.Items, position: position))
            {
                UpdatePlacementControls();
                PlacementChanged();
            }
        }

        private void UpdatePlacementControls()
        {
            DockPosition position = library.Position;
            Find<TextBlock>("TopCheck").Visibility = position == DockPosition.Top ? Visibility.Visible : Visibility.Hidden;
            Find<TextBlock>("LeftCheck").Visibility = position == DockPosition.Left ? Visibility.Visible : Visibility.Hidden;
            Find<TextBlock>("RightCheck").Visibility = position == DockPosition.Right ? Visibility.Visible : Visibility.Hidden;
            string glyph = position == DockPosition.Top ? "UpIcon" : (position == DockPosition.Left ? "LeftIcon" : "RightIcon");
            Find<Path>("CollapseGlyph").Data = (Geometry)Window.FindResource(glyph);
        }

        private void UpdateDensity()
        {
            items.Tag = library.Summary ? "Summary" : null;
            density.Content = library.Summary ? "摘要" : "紧凑";
            density.ToolTip = library.Summary ? "切换为紧凑列表" : "切换为摘要列表";
            System.Windows.Automation.AutomationProperties.SetName(density, (string)density.ToolTip);
        }

        private void ToggleSettings()
        {
            if (settings.Visibility == Visibility.Visible)
                CloseSettings(true);
            else
            {
                settings.Visibility = Visibility.Visible;
                switch (library.Position)
                {
                    case DockPosition.Top: dockTopOption.Focus(); break;
                    case DockPosition.Left: dockLeftOption.Focus(); break;
                    case DockPosition.Right: dockRightOption.Focus(); break;
                }
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Escape && rowDrag.Cancel())
            {
                args.Handled = true;
                return;
            }
            if (Confirming)
            {
                if (args.Key == Key.Escape)
                {
                    FinishConfirmation(false);
                    args.Handled = true;
                }
                return;
            }
            if (args.Key == Key.Escape)
            {
                if (settings.Visibility == Visibility.Visible)
                    CloseSettings(true);
                else
                {
                    FrameworkElement source = args.OriginalSource as FrameworkElement;
                    if (!creating && inline != null && source != null && source.DataContext == inline)
                        CancelInline();
                    else
                        CollapseRequested();
                }
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.N)
                BeginNew();
            else if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.F && !creating)
            {
                search.Focus();
                search.SelectAll();
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && (args.Key == Key.S || args.Key == Key.Enter) && (creating || inline != null))
            {
                if (creating)
                    SaveNew();
                else
                    SaveInline();
            }
            else
                return;
            args.Handled = true;
        }

        private void ShowStatus(string message, bool error = false, bool persistent = false)
        {
            statusTimer.Stop();
            status.Text = message;
            status.ToolTip = message;
            status.Foreground = (Brush)Window.FindResource(error ? "DangerBrush" : "AccentBrush");
            if (!persistent)
                statusTimer.Start();
        }

        private void ResetStatus()
        {
            statusTimer.Stop();
            status.Text = shortcutHint;
            status.ToolTip = shortcutHint;
            status.Foreground = (Brush)Window.FindResource("SecondaryBrush");
        }

        private T Find<T>(string name) where T : class
        {
            return (T)Window.FindName(name);
        }

        private static Visibility ShowWhen(bool condition)
        {
            return condition ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
