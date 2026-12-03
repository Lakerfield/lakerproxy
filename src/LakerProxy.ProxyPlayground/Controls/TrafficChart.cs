using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using LakerProxy.ProxyPlayground.Tools;
using LakerProxy.ProxyPlayground.ViewModels;

namespace LakerProxy.ProxyPlayground.Controls
{
  public enum TrafficChartKind
  {
    /// <summary>bytes in and out per second, two lines</summary>
    InOut,
    /// <summary>requests (incl. websocket upgrades) per second</summary>
    Requests,
    /// <summary>active connections</summary>
    Connections,
  }

  /// <summary>
  /// Small line chart of the last minutes of <see cref="TrafficHistory"/>: a fixed time window
  /// that fills from the left, y from zero to a rounded maximum, one or two thin lines, the
  /// current values in the header and a crosshair with the values under the mouse.
  /// Drawn directly in OnRender, so one sample per second costs nothing noticeable.
  /// </summary>
  public class TrafficChart : FrameworkElement
  {
    public static readonly DependencyProperty HistoryProperty = DependencyProperty.Register(
      nameof(History), typeof(TrafficHistory), typeof(TrafficChart), new PropertyMetadata(null, OnHistoryChanged));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
      nameof(Kind), typeof(TrafficChartKind), typeof(TrafficChart), new PropertyMetadata(TrafficChartKind.Requests, (d, e) => ((TrafficChart)d).InvalidateVisual()));

    public TrafficHistory History
    {
      get => (TrafficHistory)GetValue(HistoryProperty);
      set => SetValue(HistoryProperty, value);
    }

    public TrafficChartKind Kind
    {
      get => (TrafficChartKind)GetValue(KindProperty);
      set => SetValue(KindProperty, value);
    }

    private sealed class Series
    {
      public string Name;
      public Func<TrafficSample, double> Value;
      public Brush Brush;
      public Pen Pen;
    }

    // reference palette: categorical slots 1 (blue) and 2 (orange), chrome in neutral ink
    private static readonly Brush SeriesBlue = Freeze(new SolidColorBrush(Color.FromRgb(0x2A, 0x78, 0xD6)));
    private static readonly Brush SeriesOrange = Freeze(new SolidColorBrush(Color.FromRgb(0xEB, 0x68, 0x34)));
    private static readonly Brush Surface = Freeze(new SolidColorBrush(Color.FromRgb(0xFC, 0xFC, 0xFB)));
    private static readonly Brush InkPrimary = Freeze(new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0B)));
    private static readonly Brush InkSecondary = Freeze(new SolidColorBrush(Color.FromRgb(0x52, 0x51, 0x4E)));
    private static readonly Brush InkMuted = Freeze(new SolidColorBrush(Color.FromRgb(0x89, 0x87, 0x81)));
    private static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0xE1, 0xE0, 0xD9)), 1));
    private static readonly Pen BaselinePen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0xC3, 0xC2, 0xB7)), 1));
    private static readonly Pen CrosshairPen = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x89, 0x87, 0x81)), 1) { DashStyle = DashStyles.Dash });
    private static readonly Pen MarkerRing = Freeze(new Pen(Surface, 2));
    private static readonly Pen BluePen = LinePen(SeriesBlue);
    private static readonly Pen OrangePen = LinePen(SeriesOrange);
    private static readonly Pen TooltipBorder = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x1A, 0x0B, 0x0B, 0x0B)), 1));
    private static readonly Typeface Font = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private const double FontSize = 11;
    private const double HeaderHeight = 16;
    private const double PaddingX = 4;
    private const double PaddingBottom = 3;

    private int _hoverIndex = -1;
    private Point _hoverPoint;

    public TrafficChart()
    {
      ClipToBounds = true;
      SnapsToDevicePixels = true;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
      freezable.Freeze();
      return freezable;
    }

    private static void OnHistoryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
      var chart = (TrafficChart)d;
      if (e.OldValue is TrafficHistory old)
        old.Changed -= chart.HistoryChanged;
      if (e.NewValue is TrafficHistory history)
        history.Changed += chart.HistoryChanged;
      chart.InvalidateVisual();
    }

    private void HistoryChanged(object sender, EventArgs e)
    {
      InvalidateVisual();
    }

    private Series[] GetSeries()
    {
      switch (Kind)
      {
        case TrafficChartKind.InOut:
          return new[]
          {
            new Series() { Name = "in", Value = s => s.BytesInPerSecond, Brush = SeriesBlue, Pen = BluePen },
            new Series() { Name = "out", Value = s => s.BytesOutPerSecond, Brush = SeriesOrange, Pen = OrangePen },
          };
        case TrafficChartKind.Connections:
          return new[] { new Series() { Name = "conn", Value = s => s.Connections, Brush = SeriesBlue, Pen = BluePen } };
        default:
          return new[] { new Series() { Name = "req/s", Value = s => s.RequestsPerSecond, Brush = SeriesBlue, Pen = BluePen } };
      }
    }

    private static Pen LinePen(Brush brush)
    {
      return Freeze(new Pen(brush, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    }

    private string FormatValue(double value)
    {
      switch (Kind)
      {
        case TrafficChartKind.InOut:
          return ByteFormat.Format(value) + "/s";
        case TrafficChartKind.Connections:
          return value.ToString("0", CultureInfo.InvariantCulture);
        default:
          return value.ToString("0.0", CultureInfo.InvariantCulture);
      }
    }

    /// <summary>
    /// Rounds the axis maximum up to 1, 2 or 5 times a power of ten (of 1024 for bytes),
    /// so the scale only changes when the traffic really outgrows it
    /// </summary>
    private double NiceMaximum(double max)
    {
      if (max <= 0)
        return 1;

      double unit = 1;
      if (Kind == TrafficChartKind.InOut)
        while (max / unit >= 1024)
          unit *= 1024;

      var value = max / unit;
      var exponent = Math.Floor(Math.Log10(value));
      var magnitude = Math.Pow(10, exponent);
      var fraction = value / magnitude;
      var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
      return nice * magnitude * unit;
    }

    /// <summary>
    /// Axis range for the window. Rates start at zero; connections are a level of a few
    /// thousand that moves by a handful per window, so that chart zooms in on the window's
    /// own minimum and maximum (rounded outward to a round step) to make the change visible.
    /// </summary>
    private (double min, double max) AxisRange(double min, double max)
    {
      if (Kind != TrafficChartKind.Connections)
        return (0, NiceMaximum(max));

      var range = Math.Max(max - min, 1);
      var stepMagnitude = Math.Pow(10, Math.Floor(Math.Log10(range / 4)));
      var stepFraction = range / 4 / stepMagnitude;
      // whole connections only, so the axis labels never show fractions
      var step = Math.Max(1, (stepFraction <= 1 ? 1 : stepFraction <= 2 ? 2 : stepFraction <= 5 ? 5 : 10) * stepMagnitude);
      var axisMin = Math.Max(0, Math.Floor(min / step) * step);
      var axisMax = Math.Ceiling(max / step) * step;
      if (axisMax <= axisMin)
        axisMax = axisMin + step;
      return (axisMin, axisMax);
    }

    protected override void OnRender(DrawingContext dc)
    {
      var width = ActualWidth;
      var height = ActualHeight;
      if (width <= 0 || height <= 0)
        return;

      dc.DrawRectangle(Surface, null, new Rect(0, 0, width, height));

      var plotLeft = PaddingX;
      var plotRight = width - PaddingX;
      var plotTop = HeaderHeight;
      var plotBottom = height - PaddingBottom;
      var plotWidth = plotRight - plotLeft;
      var plotHeight = plotBottom - plotTop;
      if (plotWidth <= 0 || plotHeight <= 0)
        return;

      var history = History;
      var samples = history?.Samples ?? Array.Empty<TrafficSample>();
      var capacity = Math.Max(2, history?.Capacity ?? TrafficHistory.DefaultCapacity);
      var series = GetSeries();

      var max = samples.Count == 0 ? 0 : series.Max(s => samples.Max(s.Value));
      var min = samples.Count == 0 ? 0 : series.Min(s => samples.Min(s.Value));
      var (axisMin, axisMax) = AxisRange(min, max);

      // grid: hairline at the top (axis maximum) and halfway, baseline at zero
      var pixel = 0.5;
      dc.DrawLine(GridPen, new Point(plotLeft, Math.Round(plotTop) + pixel), new Point(plotRight, Math.Round(plotTop) + pixel));
      dc.DrawLine(GridPen, new Point(plotLeft, Math.Round(plotTop + plotHeight / 2) + pixel), new Point(plotRight, Math.Round(plotTop + plotHeight / 2) + pixel));
      dc.DrawLine(BaselinePen, new Point(plotLeft, Math.Round(plotBottom) + pixel), new Point(plotRight, Math.Round(plotBottom) + pixel));

      // header: name and current value per series, a swatch carries the identity
      var x = plotLeft;
      foreach (var s in series)
      {
        dc.DrawRoundedRectangle(s.Brush, null, new Rect(x, 4, 8, 8), 2, 2);
        x += 12;
        var current = samples.Count == 0 ? "" : FormatValue(s.Value(samples[samples.Count - 1]));
        // a level (connections) also shows how far it moved since the start of the window
        if (Kind == TrafficChartKind.Connections && samples.Count > 1)
        {
          var delta = s.Value(samples[samples.Count - 1]) - s.Value(samples[0]);
          current += $" ({delta:+0;-0;+0})";
        }
        var text = Text($"{s.Name} {current}", InkSecondary);
        dc.DrawText(text, new Point(x, 1));
        x += text.Width + 12;
      }

      // axis maximum just under the top line, the minimum above the baseline when it is not zero
      var maxText = Text(FormatValue(axisMax), InkMuted);
      dc.DrawText(maxText, new Point(plotRight - maxText.Width, plotTop + 1));
      if (axisMin > 0)
      {
        var minText = Text(FormatValue(axisMin), InkMuted);
        dc.DrawText(minText, new Point(plotRight - minText.Width, plotBottom - minText.Height - 1));
      }

      if (samples.Count == 0)
        return;

      var step = plotWidth / (capacity - 1);
      double X(int index) => plotLeft + index * step;
      double Y(double value) => plotBottom - Math.Max(0, Math.Min(1, (value - axisMin) / (axisMax - axisMin))) * plotHeight;

      foreach (var s in series)
      {
        if (samples.Count == 1)
        {
          dc.DrawEllipse(s.Brush, null, new Point(X(0), Y(s.Value(samples[0]))), 2, 2);
          continue;
        }
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
          context.BeginFigure(new Point(X(0), Y(s.Value(samples[0]))), false, false);
          for (var i = 1; i < samples.Count; i++)
            context.LineTo(new Point(X(i), Y(s.Value(samples[i]))), true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, s.Pen, geometry);
      }

      // hover: crosshair on the nearest sample, markers on the lines and the values in a box
      if (_hoverIndex < 0 || _hoverIndex >= samples.Count)
        return;

      var sample = samples[_hoverIndex];
      var hoverX = Math.Round(X(_hoverIndex)) + pixel;
      dc.DrawLine(CrosshairPen, new Point(hoverX, plotTop), new Point(hoverX, plotBottom));
      foreach (var s in series)
        dc.DrawEllipse(s.Brush, MarkerRing, new Point(X(_hoverIndex), Y(s.Value(sample))), 4, 4);

      var lines = new List<FormattedText> { Text(sample.Time.ToString("HH:mm:ss"), InkMuted) };
      lines.AddRange(series.Select(s => Text($"{s.Name} {FormatValue(s.Value(sample))}", InkPrimary)));
      var boxWidth = lines.Max(l => l.Width) + 12;
      var boxHeight = lines.Sum(l => l.Height) + 8;
      var boxX = hoverX + 8 + boxWidth > plotRight ? hoverX - 8 - boxWidth : hoverX + 8;
      var boxY = Math.Max(plotTop, Math.Min(plotBottom - boxHeight, _hoverPoint.Y - boxHeight / 2));
      dc.DrawRoundedRectangle(Surface, TooltipBorder, new Rect(boxX, boxY, boxWidth, boxHeight), 3, 3);
      var lineY = boxY + 4;
      foreach (var line in lines)
      {
        dc.DrawText(line, new Point(boxX + 6, lineY));
        lineY += line.Height;
      }
    }

    private FormattedText Text(string text, Brush brush)
    {
      return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Font, FontSize, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
      base.OnMouseMove(e);
      var samples = History?.Samples;
      if (samples == null || samples.Count == 0)
        return;

      var capacity = Math.Max(2, History.Capacity);
      var plotWidth = ActualWidth - 2 * PaddingX;
      var position = e.GetPosition(this);
      var index = (int)Math.Round((position.X - PaddingX) / plotWidth * (capacity - 1));
      index = Math.Max(0, Math.Min(samples.Count - 1, index));

      _hoverPoint = position;
      if (index != _hoverIndex)
      {
        _hoverIndex = index;
        InvalidateVisual();
      }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
      base.OnMouseLeave(e);
      if (_hoverIndex < 0)
        return;
      _hoverIndex = -1;
      InvalidateVisual();
    }
  }
}
