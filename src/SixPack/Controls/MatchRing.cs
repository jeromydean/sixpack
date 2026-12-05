using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SixPack.Controls;

public class MatchRing : Control
{
  public static readonly StyledProperty<int> FoundProperty =
    AvaloniaProperty.Register<MatchRing, int>(nameof(Found));

  public static readonly StyledProperty<int> TotalProperty =
    AvaloniaProperty.Register<MatchRing, int>(nameof(Total));

  public static readonly StyledProperty<IBrush?> TrackBrushProperty =
    AvaloniaProperty.Register<MatchRing, IBrush?>(nameof(TrackBrush));

  public static readonly StyledProperty<IBrush?> ProgressBrushProperty =
    AvaloniaProperty.Register<MatchRing, IBrush?>(nameof(ProgressBrush));

  static MatchRing()
  {
    AffectsRender<MatchRing>(FoundProperty, TotalProperty, TrackBrushProperty, ProgressBrushProperty);
  }

  public int Found
  {
    get => GetValue(FoundProperty);
    set => SetValue(FoundProperty, value);
  }

  public int Total
  {
    get => GetValue(TotalProperty);
    set => SetValue(TotalProperty, value);
  }

  public IBrush? TrackBrush
  {
    get => GetValue(TrackBrushProperty);
    set => SetValue(TrackBrushProperty, value);
  }

  public IBrush? ProgressBrush
  {
    get => GetValue(ProgressBrushProperty);
    set => SetValue(ProgressBrushProperty, value);
  }

  public override void Render(DrawingContext context)
  {
    Rect bounds = Bounds;
    double stroke = 8;
    double radius = (Math.Min(bounds.Width, bounds.Height) / 2) - stroke;
    if (radius <= 0)
    {
      return;
    }

    Point center = new(bounds.Width / 2, bounds.Height / 2);
    IBrush track = TrackBrush ?? Brushes.DimGray;
    IBrush progress = ProgressBrush ?? Brushes.DeepSkyBlue;
    Pen trackPen = new(track, stroke);
    context.DrawEllipse(null, trackPen, center, radius, radius);

    if (Total <= 0 || Found <= 0)
    {
      return;
    }

    double sweep = 360.0 * Math.Min(Found, Total) / Total;
    Pen progressPen = new(progress, stroke)
    {
      LineCap = PenLineCap.Round,
    };
    if (sweep >= 359.9)
    {
      context.DrawEllipse(null, progressPen, center, radius, radius);
      return;
    }

    StreamGeometry geometry = new();
    using (StreamGeometryContext geometryContext = geometry.Open())
    {
      geometryContext.BeginFigure(PointOnCircle(center, radius, -90), isFilled: false);
      geometryContext.ArcTo(
        PointOnCircle(center, radius, -90 + sweep),
        new Size(radius, radius),
        rotationAngle: 0,
        isLargeArc: sweep > 180,
        SweepDirection.Clockwise);
    }

    context.DrawGeometry(null, progressPen, geometry);
  }

  private static Point PointOnCircle(Point center, double radius, double degrees)
  {
    double radians = degrees * Math.PI / 180.0;
    return new Point(
      center.X + (radius * Math.Cos(radians)),
      center.Y + (radius * Math.Sin(radians)));
  }
}
