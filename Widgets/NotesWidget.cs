using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Velora.Core;
using WpfButton = System.Windows.Controls.Button;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace Velora.Widgets;

public sealed class NotesWidget : WidgetShellWindow
{
    public NotesWidget(AppConfig cfg, ThemePalette theme) : base(cfg, theme)
    {
        NotesStore.Changed += () => Dispatcher.Invoke(RebuildContent);
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.NotesX, Cfg.NotesY);
    protected override void SetPositionFraction(double x, double y) { Cfg.NotesX = x; Cfg.NotesY = y; }
    protected override double GetWidgetScale() => Cfg.NotesScale;
    protected override bool IsWidgetEnabled() => Cfg.NotesEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.NotesEnabled = enabled;

    protected override void RebuildContent()
    {
        var root = new DockPanel { Width = 236, Height = 212 };

        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(hdr, Dock.Top);
        hdr.Children.Add(new TextBlock { Text = "NOTAS & TAREFAS", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, VerticalAlignment = VerticalAlignment.Center });
        var count = new TextBlock { Text = $"{NotesStore.Items.Count(i => !i.Done)} pendentes", FontSize = 10, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(count, Dock.Right);
        hdr.Children.Add(count);
        root.Children.Add(hdr);

        // Quick inline add box pinned at bottom
        var addWrap = new Border
        {
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 145)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 150)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 4, 6, 4),
            Margin = new Thickness(0, 8, 0, 0)
        };
        DockPanel.SetDock(addWrap, Dock.Bottom);
        var addRow = new DockPanel();
        var tb = new WpfTextBox
        {
            Background = System.Windows.Media.Brushes.Transparent,
            Foreground = Theme.TextPrimaryBrush,
            CaretBrush = Theme.AccentABrush,
            BorderThickness = new Thickness(0),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        var placeholder = new TextBlock
        {
            Text = "+ Nova nota (Enter)...",
            Foreground = Theme.TextMutedBrush,
            FontSize = 11.5,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0)
        };
        tb.TextChanged += (_, _) => placeholder.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(tb.Text))
            {
                NotesStore.Add(tb.Text);
                tb.Clear();
            }
        };

        var inputGrid = new Grid();
        inputGrid.Children.Add(placeholder);
        inputGrid.Children.Add(tb);
        addRow.Children.Add(inputGrid);
        addWrap.Child = addRow;
        root.Children.Add(addWrap);

        // Scrollable notes list keeps height 100% fixed regardless of note count
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var list = new StackPanel();
        foreach (var item in NotesStore.Items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 3) };

            var chk = new WpfButton
            {
                Content = item.Done ? "✓" : "",
                Width = 18, Height = 18, Margin = new Thickness(0, 1, 8, 0),
                Background = item.Done ? Theme.AccentABrush : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 90)),
                Foreground = Theme.OnAccentBrush, BorderThickness = new Thickness(0),
                FontSize = 10.5, FontWeight = FontWeights.Bold, Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Top
            };
            string id = item.Id;
            chk.Click += (_, _) => NotesStore.Toggle(id);

            var del = new WpfButton
            {
                Content = "×", Width = 18, Height = 18,
                Background = System.Windows.Media.Brushes.Transparent,
                Foreground = Theme.TextMutedBrush, BorderThickness = new Thickness(0),
                FontSize = 12, Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = 0.7
            };
            del.Click += (_, _) => NotesStore.Remove(id);
            DockPanel.SetDock(del, Dock.Right);

            var txt = new TextBlock
            {
                Text = item.Text,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = item.Done ? Theme.TextMutedBrush : Theme.TextPrimaryBrush,
                TextDecorations = item.Done ? TextDecorations.Strikethrough : null,
                VerticalAlignment = VerticalAlignment.Center
            };

            row.Children.Add(chk);
            row.Children.Add(del);
            row.Children.Add(txt);
            list.Children.Add(row);
        }
        scroll.Content = list;
        root.Children.Add(scroll);

        ContentHost.Child = root;
    }
}
