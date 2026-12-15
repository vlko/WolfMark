using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using WolfMark.App.ViewModels;
using WolfMark.Core.Tags;
using WolfMark.Desktop.Theming;

namespace WolfMark.Desktop.Views;

/// <summary>
/// The day at a glance above the day page (M9-02, ADR 0022), as src/WolfMark.App/Views/DayStripView.cs: the 24
/// hours as one strip of a fixed height – notes and Claude Code turns as bands in their tags' colours (a zone
/// only for what the day has), the time outside the working hours striped as a past day of the week band, a mark for now, and a frame over
/// the part of the day that is in view below. A click scrolls the page to the event under it. Where things are is <see cref="DayStripLayout"/>, shared by both apps.
/// </summary>
internal sealed class DayStripView : UserControl
{
    private readonly MainViewModel _vm;
    private readonly Canvas _canvas = new() { Height = DayStripLayout.Height, Background = Brushes.Transparent, ClipToBounds = true };
    private readonly Border _frame = new() { IsHitTestVisible = false, IsVisible = false, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3) };
    private List<DayStripBar> _bars = [];
    private (int From, int To)? _visible;

    public DayStripView(MainViewModel vm)
    {
        _vm = vm;
        Content = _canvas;
        Margin = new Thickness(0, 0, 0, 10);
        Cursor = new Cursor(StandardCursorType.Hand);
        _canvas.SizeChanged += (_, _) => Rebuild();
        _canvas.PointerPressed += (_, e) =>
        {
            var point = e.GetPosition(_canvas);
            if (e.GetCurrentPoint(_canvas).Properties.IsLeftButtonPressed
                && DayStripLayout.SectionAt(_vm.Day.Strip, _bars, point.X, point.Y, _canvas.Bounds.Width) is >= 0 and var section)
            {
                e.Handled = true;
                SectionPicked?.Invoke(this, section);
            }
        };
    }

    /// <summary>An event of the page was picked on the strip (its index among the page's sections).</summary>
    public event EventHandler<int>? SectionPicked;

    /// <summary>The page changed, or the colours did: the strip is built anew.</summary>
    public void Rebuild()
    {
        var width = _canvas.Bounds.Width;
        _canvas.Children.Clear();
        if (width <= 0)
        {
            return;
        }

        var strip = _vm.Day.Strip;
        var page = _vm.Day.Page;

        // Outside the working hours of the settings (a day that is no working day: all of it) the strip is a shade
        // darker – what was done there stands out. Under the hours' hairs and the bands.
        foreach (var (from, to) in _vm.Day.OffHours)
        {
            var left = DayStripLayout.X(from, width);
            var right = DayStripLayout.X(to, width);
            if (right > left)
            {
                // As an empty past day of the week band: the empty cell's grey under stripes of the paper.
                Add(new Rectangle { Width = right - left, Height = DayStripLayout.ZonesHeight, Fill = Palette.EmptyCell, IsHitTestVisible = false }, left, DayStripLayout.ZonesTop);
                Add(new Rectangle { Width = right - left, Height = DayStripLayout.ZonesHeight, Fill = Palette.PastHatch, IsHitTestVisible = false }, left, DayStripLayout.ZonesTop);
            }
        }

        // The hours: a hair for each, a darker one and its number every third.
        for (var hour = 0; hour <= 24; hour++)
        {
            var x = Math.Min(width - 1, Math.Round(DayStripLayout.X(hour * 60, width)));
            var major = hour % 3 == 0;
            Add(new Rectangle { Width = 1, Height = DayStripLayout.ZonesHeight + DayStripLayout.Gap, Fill = Palette.Divider, Opacity = major ? 1 : 0.55, IsHitTestVisible = false }, x, DayStripLayout.LabelHeight);
            if (major)
            {
                var label = Typo.Caps(hour.ToString(CultureInfo.InvariantCulture), 10, Palette.InkTertiary);
                label.IsHitTestVisible = false;
                Add(label, hour == 24 ? x - 13 : x + 3, 0);
            }
        }

        _bars = DayStripLayout.Bars(strip, width);
        foreach (var bar in _bars)
        {
            var color = bar.Band.Tag is { Length: > 0 } tag ? Palette.ToColor(_vm.Host.Tags.GetColor(tag)) : Palette.ToColor(TagPalette.Untagged);
            var rect = new Rectangle
            {
                Width = bar.Width,
                Height = bar.Height,
                Fill = new SolidColorBrush(color),
                Opacity = bar.Opacity,
                RadiusX = Math.Min(2, bar.Height / 2),
                RadiusY = Math.Min(2, bar.Height / 2),
            };
            ToolTip.SetTip(rect, DayPageViewModel.BandTip(page, bar.Band));
            Add(rect, bar.X, bar.Y);
        }

        if (strip.Now is { } now)
        {
            Add(new Rectangle { Width = 2, Height = DayStripLayout.ZonesHeight + DayStripLayout.Gap, Fill = Palette.Accent, IsHitTestVisible = false },
                Math.Min(width - 2, Math.Round(DayStripLayout.X(now, width))), DayStripLayout.LabelHeight);
        }

        // The part of the day in view: a box around it, as the window of a minimap – drawn last, over the bands. A
        // whole outline: two rules above and below alone read as stray lines.
        _frame.BorderBrush = Palette.Ink;
        _frame.Background = new SolidColorBrush(Palette.Ink.Color, 0.12); // darker than the striped off-hours under it
        _frame.Height = DayStripLayout.FrameHeight;
        Canvas.SetTop(_frame, DayStripLayout.FrameTop);
        _canvas.Children.Add(_frame);
        PlaceFrame();
    }

    /// <summary>The part of the day that is in view on the page: the frame moves there; the strip is not rebuilt.</summary>
    public void SetVisible((int From, int To)? span)
    {
        _visible = span;
        PlaceFrame();
    }

    private void PlaceFrame()
    {
        var width = _canvas.Bounds.Width;
        _frame.IsVisible = _visible is not null && width > 0;
        if (_visible is { } span && width > 0)
        {
            var (x, w) = DayStripLayout.Frame(span.From, span.To, width);
            _frame.Width = w;
            Canvas.SetLeft(_frame, x);
        }
    }

    private void Add(Control control, double x, double y)
    {
        Canvas.SetLeft(control, x);
        Canvas.SetTop(control, y);
        _canvas.Children.Add(control);
    }
}
