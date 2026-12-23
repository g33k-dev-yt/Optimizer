using System;
using System.Windows;
using System.Windows.Media;

namespace Optimizer
{
    /// <summary>
    /// Small 60-second history trace drawn straight onto a FrameworkElement (no chart library).
    /// Values are laid out oldest (left) to newest (right); NaN values break the line so a missing
    /// sensor reading shows as a gap. Optional fixed ceiling draws a faint reference line.
    /// </summary>
    public sealed class Sparkline : FrameworkElement
    {
        double[] values = new double[0];
        int count;
        Color stroke = Color.FromRgb(0x52, 0xD6, 0xB8);
        Color? fill;
        double ceiling = double.NaN;   // fixed top of the scale (NaN = auto from the data)
        double floor = 0;              // fixed bottom of the scale
        double minSpan = 10;           // never zoom in tighter than this span, so noise stays flat
        double reference = double.NaN; // faint horizontal marker (threshold)
        Color referenceColor = Color.FromArgb(120, 0xEF, 0x62, 0x59);

        public Sparkline(double height)
        {
            Height = height;
            IsHitTestVisible = false;
            SnapsToDevicePixels = true;
            ClipToBounds = true;
        }

        public void SetColors(Color line, Color? areaFill)
        {
            stroke = line;
            fill = areaFill;
            InvalidateVisual();
        }

        public void SetCeiling(double top)
        {
            ceiling = top;
        }

        public void SetFloor(double bottom)
        {
            floor = bottom;
        }

        public void SetReference(double value)
        {
            reference = value;
        }

        /// <summary>Smallest value range the auto scale will ever use, so a calm signal stays readable instead of amplified noise.</summary>
        public void SetMinSpan(double span)
        {
            minSpan = span > 1 ? span : 1;
        }

        public void SetData(double[] source, int length)
        {
            int n = Math.Max(0, Math.Min(length, source == null ? 0 : source.Length));
            if (values.Length < TelemetryHistory.WindowSeconds) values = new double[TelemetryHistory.WindowSeconds];
            for (int i = 0; i < TelemetryHistory.WindowSeconds; i++) values[i] = i < n ? source[i] : double.NaN;
            count = TelemetryHistory.WindowSeconds;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 2 || h <= 2) return;

            // background: a faint plot floor and top rule make the trace read like a gauge window
            Pen grid = new Pen(new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)), 1);
            grid.Freeze();
            dc.DrawLine(grid, new Point(0, 0.5), new Point(w, 0.5));
            dc.DrawLine(grid, new Point(0, h - 0.5), new Point(w, h - 0.5));
            if (count <= 0) return;

            // scale
            double lo = floor, hi = ceiling;
            if (double.IsNaN(hi))
            {
                double dataLo = double.MaxValue, dataHi = double.MinValue;
                bool any = false;
                for (int i = 0; i < count; i++)
                {
                    double v = values[i];
                    if (double.IsNaN(v)) continue;
                    any = true;
                    if (v < dataLo) dataLo = v;
                    if (v > dataHi) dataHi = v;
                }
                if (!any) return;
                hi = dataHi;
                if (hi - lo < minSpan) hi = lo + minSpan;
            }
            double span = hi - lo;
            if (span <= 0.0001) span = 1;

            // reference line (e.g. the thermal limit)
            if (!double.IsNaN(reference))
            {
                double ry = h - (reference - lo) / span * h;
                if (ry >= 0 && ry <= h)
                {
                    Pen rp = new Pen(new SolidColorBrush(referenceColor), 1);
                    rp.DashStyle = new DashStyle(new double[] { 3, 3 }, 0);
                    rp.Freeze();
                    dc.DrawLine(rp, new Point(0, ry), new Point(w, ry));
                }
            }

            double stepX = w / (TelemetryHistory.WindowSeconds - 1);
            double y0 = Y(lo, lo, span, h);

            // trace + optional area fill, segment by segment so NaN leaves a gap
            int i0 = 0;
            while (i0 < count)
            {
                while (i0 < count && double.IsNaN(values[i0])) i0++;
                int start = i0;
                while (i0 < count && !double.IsNaN(values[i0])) i0++;
                int end = i0; // exclusive
                if (end - start < 1) continue;

                if (fill.HasValue)
                {
                    StreamGeometry area = new StreamGeometry();
                    using (StreamGeometryContext g = area.Open())
                    {
                        g.BeginFigure(new Point(start * stepX, y0), true, true);
                        for (int k = start; k < end; k++) g.LineTo(new Point(k * stepX, Y(values[k], lo, span, h)), true, false);
                        g.LineTo(new Point((end - 1) * stepX, y0), true, false);
                    }
                    area.Freeze();
                    dc.DrawGeometry(new SolidColorBrush(fill.Value), null, area);
                }

                if (end - start >= 2)
                {
                    StreamGeometry line = new StreamGeometry();
                    using (StreamGeometryContext g = line.Open())
                    {
                        g.BeginFigure(new Point(start * stepX, Y(values[start], lo, span, h)), false, false);
                        for (int k = start + 1; k < end; k++) g.LineTo(new Point(k * stepX, Y(values[k], lo, span, h)), true, false);
                    }
                    line.Freeze();
                    Pen pen = new Pen(new SolidColorBrush(stroke), 1.6);
                    pen.LineJoin = PenLineJoin.Round;
                    pen.Freeze();
                    dc.DrawGeometry(null, pen, line);
                }
                else
                {
                    // a single sample: draw a dot so it is visible
                    double cx = start * stepX, cy = Y(values[start], lo, span, h);
                    dc.DrawEllipse(new SolidColorBrush(stroke), null, new Point(cx, cy), 1.5, 1.5);
                }
            }

            // newest sample marker
            double lastV = values[count - 1];
            if (!double.IsNaN(lastV))
            {
                double ly = Y(lastV, lo, span, h);
                dc.DrawEllipse(new SolidColorBrush(stroke), null, new Point(w - 2.5, ly), 2.5, 2.5);
            }
        }

        static double Y(double v, double lo, double span, double h)
        {
            double y = h - (v - lo) / span * h;
            if (y < 1) y = 1;
            if (y > h - 1) y = h - 1;
            return y;
        }
    }
}
