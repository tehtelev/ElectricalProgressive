using System;
using Cairo;
using ElectricalProgressive.Content.Block.EBlastFurnace;
using Vintagestory.API.Client;

namespace ElectricalProgressive.Content.Gui;

/// <summary>
/// Значки пустых ячеек. Контур Cairo в духе квестбука, цвет берётся у слота.
/// </summary>
public static class MachineSlotIcons
{
    public const string Gravel = "einputgravel";
    public const string Ingot = "einputingot";
    public const string Sapling = "einputsapling";
    public const string Seed = "einputseed";
    public const string Fertilizer = "einputfert";
    public const string Plant = "einputplant";
    public const string Nugget = "eoutputnugget";
    public const string Plate = "eoutputplate";
    public const string Cable = "eoutputcable";
    public const string Log = "eoutputlog";
    public const string Fruit = "eoutputfruit";
    public const string Compost = "eoutputcompost";

    private const double Box = 24;
    private const double Main = 1.65;
    private const double Fine = 1.15;
    private const double Kappa = 0.5522847498;

    public static void Register(ICoreClientAPI capi)
    {
        Bind(capi, Gravel, DrawGravel);
        Bind(capi, Ingot, DrawIngot);
        Bind(capi, Sapling, DrawSapling);
        Bind(capi, Seed, DrawSeed);
        Bind(capi, Fertilizer, DrawFertilizer);
        Bind(capi, Plant, DrawPlant);
        Bind(capi, Nugget, DrawNugget);
        Bind(capi, Plate, DrawPlate);
        Bind(capi, Cable, DrawCable);
        Bind(capi, Log, DrawLog);
        Bind(capi, Fruit, DrawFruit);
        Bind(capi, Compost, DrawCompost);
        Bind(capi, BlastFurnaceSlotIcons.Ore, DrawOre);
        Bind(capi, BlastFurnaceSlotIcons.Mold, DrawMold);
        Bind(capi, BlastFurnaceSlotIcons.Chance, DrawChance);
    }

    private static void Bind(ICoreClientAPI capi, string key, Action<Context, double[]> draw)
    {
        capi.Gui.Icons.CustomIcons[key] = (cr, x, y, width, height, rgba) =>
            Paint(cr, x, y, width, height, rgba, draw);
    }

    private static void Paint(Context cr, int x, int y, float width, float height, double[] rgba, Action<Context, double[]> draw)
    {
        if (rgba == null || rgba.Length < 3 || width < 2 || height < 2)
            return;

        cr.Save();
        double r = rgba[0];
        double g = rgba[1];
        double b = rgba[2];
        double a = rgba.Length > 3 ? rgba[3] : 1;
        // Ячейка передаёт чёрный (0,0,0,0.2) на светлый фон. Тонкий контур при 0.2 не читается.
        if (a < 0.5)
            a = Math.Clamp(a * 3.1, 0.55, 0.72);

        double size = Math.Min(width, height);
        double pad = size * 0.06;
        double scale = Math.Max(0.01, (size - pad * 2) / Box);
        cr.Translate(x + (width - size) / 2.0 + pad, y + (height - size) / 2.0 + pad);
        cr.Scale(scale, scale);
        cr.LineCap = LineCap.Round;
        cr.LineJoin = LineJoin.Round;
        draw(cr, new[] { r, g, b, a });
        cr.Restore();
    }

    private static void Shape(Context cr, double[] c, double fill, double width, Action path)
    {
        cr.NewPath();
        path();
        cr.SetSourceRGBA(c[0], c[1], c[2], c[3] * fill);
        cr.FillPreserve();
        Ink(cr, c, width);
    }

    private static void Line(Context cr, double[] c, double width, Action path)
    {
        cr.NewPath();
        path();
        Ink(cr, c, width);
    }

    private static void Ink(Context cr, double[] c, double width)
    {
        cr.SetSourceRGBA(c[0], c[1], c[2], c[3]);
        cr.LineWidth = width;
        cr.LineCap = LineCap.Round;
        cr.LineJoin = LineJoin.Round;
        cr.Stroke();
    }

    private static void Ellipse(Context cr, double cx, double cy, double rx, double ry)
    {
        double kx = rx * Kappa;
        double ky = ry * Kappa;
        cr.MoveTo(cx + rx, cy);
        cr.CurveTo(cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry);
        cr.CurveTo(cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy);
        cr.CurveTo(cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry);
        cr.CurveTo(cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy);
        cr.ClosePath();
    }

    private static void RoundRect(Context cr, double x, double y, double w, double h, double rad)
    {
        rad = Math.Min(rad, Math.Min(w, h) / 2);
        double right = x + w;
        double bottom = y + h;
        cr.MoveTo(x + rad, y);
        cr.LineTo(right - rad, y);
        cr.Arc(right - rad, y + rad, rad, -Math.PI / 2, 0);
        cr.LineTo(right, bottom - rad);
        cr.Arc(right - rad, bottom - rad, rad, 0, Math.PI / 2);
        cr.LineTo(x + rad, bottom);
        cr.Arc(x + rad, bottom - rad, rad, Math.PI / 2, Math.PI);
        cr.LineTo(x, y + rad);
        cr.Arc(x + rad, y + rad, rad, Math.PI, 3 * Math.PI / 2);
        cr.ClosePath();
    }

    private static void Quad(Context cr, double x0, double y0, double x1, double y1, double x2, double y2, double x3, double y3)
    {
        cr.MoveTo(x0, y0);
        cr.LineTo(x1, y1);
        cr.LineTo(x2, y2);
        cr.LineTo(x3, y3);
        cr.ClosePath();
    }

    private static void Pebble(Context cr, double[] c, double cx, double cy, double rx, double ry)
    {
        Shape(cr, c, 0.22, Main, () => Ellipse(cr, cx, cy, rx, ry));
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(cx - rx * 0.5, cy - ry * 0.05);
            cr.CurveTo(cx - rx * 0.42, cy - ry * 0.72, cx, cy - ry * 0.9, cx + rx * 0.22, cy - ry * 0.5);
        });
    }

    private static void Leaf(Context cr, double x0, double y0, double x1, double y1, double bulge)
    {
        double dx = x1 - x0;
        double dy = y1 - y0;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.01)
            return;

        double px = -dy / len * bulge;
        double py = dx / len * bulge;
        cr.MoveTo(x0, y0);
        cr.CurveTo(x0 + dx * 0.3 + px, y0 + dy * 0.3 + py, x1 - dx * 0.12 + px * 0.45, y1 - dy * 0.12 + py * 0.45, x1, y1);
        cr.CurveTo(x1 - dx * 0.12 - px * 0.45, y1 - dy * 0.12 - py * 0.45, x0 + dx * 0.3 - px, y0 + dy * 0.3 - py, x0, y0);
        cr.ClosePath();
    }

    private static void DrawGravel(Context cr, double[] c)
    {
        Pebble(cr, c, 12.0, 8.4, 2.3, 1.8);
        Pebble(cr, c, 7.4, 12.2, 2.9, 2.2);
        Pebble(cr, c, 16.4, 12.0, 3.0, 2.2);
        Pebble(cr, c, 5.5, 16.6, 3.1, 2.3);
        Pebble(cr, c, 12.0, 17.5, 3.5, 2.5);
        Pebble(cr, c, 18.3, 16.4, 2.9, 2.2);
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(3.2, 20.4);
            cr.CurveTo(8.0, 22.0, 16.0, 22.0, 20.8, 20.4);
        });
    }

    private static void DrawOre(Context cr, double[] c)
    {
        Shape(cr, c, 0.2, Main, () =>
        {
            cr.MoveTo(3.2, 15.0);
            cr.LineTo(5.6, 9.2);
            cr.LineTo(9.4, 7.6);
            cr.LineTo(13.0, 10.4);
            cr.LineTo(13.8, 14.8);
            cr.LineTo(10.2, 18.6);
            cr.LineTo(5.2, 18.2);
            cr.ClosePath();
        });
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(6.4, 12.2);
            cr.LineTo(8.6, 13.8);
            cr.LineTo(7.6, 16.0);
            cr.MoveTo(9.2, 10.2);
            cr.LineTo(11.4, 12.8);
        });
        Shape(cr, c, 0.24, Main, () =>
        {
            cr.MoveTo(12.2, 13.0);
            cr.LineTo(14.8, 6.6);
            cr.LineTo(19.0, 5.4);
            cr.LineTo(22.4, 8.8);
            cr.LineTo(22.0, 14.0);
            cr.LineTo(18.2, 17.2);
            cr.LineTo(13.4, 15.4);
            cr.ClosePath();
        });
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(16.2, 9.0);
            cr.LineTo(18.2, 11.4);
            cr.LineTo(16.6, 13.6);
            cr.MoveTo(19.0, 7.4);
            cr.LineTo(20.2, 7.4);
            cr.MoveTo(19.6, 6.8);
            cr.LineTo(19.6, 8.0);
        });
    }

    private static void DrawIngot(Context cr, double[] c)
    {
        Shape(cr, c, 0.16, Main, () => Quad(cr, 6.2, 9.2, 10.2, 12.4, 10.2, 17.8, 6.2, 14.6));
        Shape(cr, c, 0.22, Main, () => Quad(cr, 10.2, 12.4, 20.2, 9.6, 20.2, 15.0, 10.2, 17.8));
        Shape(cr, c, 0.3, Main, () => Quad(cr, 6.2, 9.2, 16.2, 6.4, 20.2, 9.6, 10.2, 12.4));
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(8.2, 10.8);
            cr.LineTo(18.2, 8.0);
            cr.MoveTo(12.6, 13.6);
            cr.LineTo(17.6, 12.2);
        });
    }

    private static void DrawMold(Context cr, double[] c)
    {
        cr.NewPath();
        cr.FillRule = FillRule.EvenOdd;
        RoundRect(cr, 3.0, 4.2, 18.0, 15.6, 1.5);
        cr.MoveTo(9.4, 8.6);
        cr.LineTo(14.6, 8.0);
        cr.LineTo(16.4, 14.8);
        cr.LineTo(7.6, 15.6);
        cr.ClosePath();
        cr.SetSourceRGBA(c[0], c[1], c[2], c[3] * 0.2);
        cr.FillPreserve();
        Ink(cr, c, Main);
        cr.FillRule = FillRule.Winding;
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(10.2, 4.2);
            cr.LineTo(10.2, 6.6);
            cr.MoveTo(13.8, 4.2);
            cr.LineTo(13.8, 6.6);
            cr.MoveTo(9.2, 10.2);
            cr.LineTo(14.6, 9.6);
        });
    }

    private static void DrawPlant(Context cr, double[] c)
    {
        Shape(cr, c, 0.2, Main, () => Leaf(cr, 12.0, 16.4, 3.4, 11.6, 3.1));
        Shape(cr, c, 0.2, Main, () => Leaf(cr, 12.0, 13.4, 20.6, 8.0, -2.8));
        Shape(cr, c, 0.24, Main, () => Leaf(cr, 12.0, 9.4, 9.2, 2.8, 2.2));
        Shape(cr, c, 0.24, Main, () => Leaf(cr, 12.0, 9.2, 16.6, 3.2, -1.8));
        Line(cr, c, Main, () =>
        {
            cr.MoveTo(12.0, 21.2);
            cr.CurveTo(11.4, 17.4, 12.4, 13.2, 12.0, 8.6);
        });
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(12.0, 16.0);
            cr.LineTo(5.4, 12.4);
            cr.MoveTo(12.0, 13.2);
            cr.LineTo(18.4, 9.0);
            cr.MoveTo(12.0, 9.4);
            cr.LineTo(10.0, 4.2);
            cr.MoveTo(12.0, 9.2);
            cr.LineTo(15.2, 4.6);
        });
    }

    private static void DrawSapling(Context cr, double[] c)
    {
        Shape(cr, c, 0.18, Fine, () => Ellipse(cr, 12.0, 20.4, 5.6, 1.5));
        Shape(cr, c, 0.22, Main, () =>
        {
            cr.MoveTo(12.0, 3.6);
            cr.CurveTo(15.6, 3.0, 18.4, 5.2, 18.4, 8.0);
            cr.CurveTo(21.4, 8.4, 22.6, 11.2, 20.6, 13.2);
            cr.CurveTo(20.8, 15.4, 18.0, 16.6, 15.6, 15.2);
            cr.CurveTo(14.2, 16.8, 10.2, 16.8, 8.8, 15.0);
            cr.CurveTo(6.0, 16.0, 3.4, 14.0, 4.2, 11.4);
            cr.CurveTo(2.4, 10.0, 3.2, 6.8, 6.4, 6.6);
            cr.CurveTo(6.6, 4.4, 9.0, 3.2, 12.0, 3.6);
            cr.ClosePath();
        });
        Shape(cr, c, 0.28, Main, () => Quad(cr, 10.7, 14.6, 13.3, 14.6, 13.5, 19.8, 10.5, 19.8));
    }

    private static void DrawSeed(Context cr, double[] c)
    {
        Shape(cr, c, 0.22, Main, () => Ellipse(cr, 12.0, 15.6, 6.4, 4.2));
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(7.6, 14.6);
            cr.CurveTo(10.2, 13.4, 13.8, 16.6, 16.6, 14.8);
        });
        Line(cr, c, Main, () =>
        {
            cr.MoveTo(12.0, 11.6);
            cr.CurveTo(11.4, 9.4, 12.2, 7.6, 11.6, 6.4);
        });
        Shape(cr, c, 0.24, Main, () => Leaf(cr, 11.6, 6.6, 7.6, 7.6, 1.5));
        Shape(cr, c, 0.24, Main, () => Leaf(cr, 11.6, 6.2, 15.6, 4.4, -1.4));
    }

    private static void DrawFertilizer(Context cr, double[] c)
    {
        Shape(cr, c, 0.2, Main, () =>
        {
            cr.MoveTo(8.0, 10.2);
            cr.CurveTo(5.0, 11.2, 4.2, 15.4, 5.6, 18.4);
            cr.CurveTo(7.0, 21.4, 17.0, 21.4, 18.4, 18.4);
            cr.CurveTo(19.8, 15.4, 19.0, 11.2, 16.0, 10.2);
            cr.LineTo(14.4, 7.2);
            cr.CurveTo(13.4, 9.0, 12.6, 9.4, 12.0, 8.4);
            cr.CurveTo(11.4, 9.4, 10.6, 9.0, 9.6, 7.2);
            cr.ClosePath();
        });
        Line(cr, c, Main, () =>
        {
            cr.MoveTo(7.6, 10.6);
            cr.CurveTo(10.0, 12.0, 14.0, 12.0, 16.4, 10.6);
        });
        Shape(cr, c, 0.4, Fine, () => Ellipse(cr, 12.0, 10.8, 0.7, 0.7));
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(12.0, 11.4);
            cr.CurveTo(10.6, 13.0, 10.2, 13.4, 9.2, 14.4);
            cr.MoveTo(12.0, 11.4);
            cr.CurveTo(13.4, 13.0, 13.8, 13.4, 14.8, 14.4);
        });
        Shape(cr, c, 0.22, Main, () => Leaf(cr, 9.6, 17.2, 15.4, 15.0, 2.0));
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(9.8, 17.0);
            cr.LineTo(14.6, 15.4);
        });
        Shape(cr, c, 0.55, Fine, () => Ellipse(cr, 18.6, 19.2, 0.55, 0.55));
        Shape(cr, c, 0.55, Fine, () => Ellipse(cr, 20.2, 17.8, 0.45, 0.45));
        Shape(cr, c, 0.55, Fine, () => Ellipse(cr, 20.6, 19.8, 0.4, 0.4));
    }

    private static void DrawNugget(Context cr, double[] c)
    {
        Shape(cr, c, 0.16, Main, () => Ellipse(cr, 5.2, 17.4, 1.7, 1.3));
        Shape(cr, c, 0.24, Main, () =>
        {
            cr.MoveTo(8.4, 13.2);
            cr.CurveTo(6.2, 10.0, 7.6, 6.0, 11.8, 5.6);
            cr.CurveTo(14.4, 5.2, 16.0, 6.8, 17.8, 6.2);
            cr.CurveTo(21.0, 7.2, 21.8, 11.0, 20.4, 13.8);
            cr.CurveTo(21.2, 16.8, 18.2, 19.6, 14.4, 19.0);
            cr.CurveTo(11.0, 20.2, 7.4, 18.0, 7.2, 15.2);
            cr.CurveTo(6.6, 14.4, 7.4, 13.8, 8.4, 13.2);
            cr.ClosePath();
        });
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(10.2, 9.6);
            cr.LineTo(12.8, 12.2);
            cr.LineTo(11.2, 15.2);
            cr.MoveTo(15.2, 8.8);
            cr.LineTo(17.2, 12.0);
            cr.MoveTo(10.6, 8.2);
            cr.CurveTo(12.2, 7.2, 14.0, 7.6, 15.2, 8.6);
        });
    }

    private static void DrawPlate(Context cr, double[] c)
    {
        Shape(cr, c, 0.16, Main, () => Quad(cr, 2.2, 11.4, 9.0, 14.4, 9.0, 16.4, 2.2, 13.4));
        Shape(cr, c, 0.22, Main, () => Quad(cr, 9.0, 14.4, 21.6, 10.0, 21.6, 12.0, 9.0, 16.4));
        Shape(cr, c, 0.3, Main, () => Quad(cr, 2.2, 11.4, 14.6, 6.8, 21.6, 10.0, 9.0, 14.4));
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(6.2, 12.0);
            cr.LineTo(17.4, 8.4);
        });
        Shape(cr, c, 0.15, Fine, () => Ellipse(cr, 8.4, 11.8, 0.7, 0.55));
        Shape(cr, c, 0.15, Fine, () => Ellipse(cr, 14.2, 9.8, 0.7, 0.55));
    }

    private static void DrawCable(Context cr, double[] c)
    {
        Line(cr, c, Main, () =>
        {
            cr.MoveTo(7.0, 13.2);
            cr.CurveTo(10.2, 13.2, 10.6, 18.0, 14.4, 17.4);
            cr.CurveTo(16.8, 17.0, 16.4, 13.2, 17.2, 13.2);
        });
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(7.0, 11.6);
            cr.CurveTo(10.0, 11.6, 10.4, 16.2, 14.2, 15.6);
            cr.CurveTo(16.4, 15.2, 16.2, 11.6, 17.2, 11.6);
        });
        Shape(cr, c, 0.22, Main, () => RoundRect(cr, 2.0, 8.2, 5.0, 7.6, 1.1));
        Shape(cr, c, 0.22, Main, () => RoundRect(cr, 17.0, 8.2, 5.0, 7.6, 1.1));
        Line(cr, c, Main, () =>
        {
            cr.MoveTo(2.0, 10.6);
            cr.LineTo(0.5, 10.6);
            cr.MoveTo(2.0, 13.4);
            cr.LineTo(0.5, 13.4);
            cr.MoveTo(22.0, 10.6);
            cr.LineTo(23.5, 10.6);
            cr.MoveTo(22.0, 13.4);
            cr.LineTo(23.5, 13.4);
            cr.MoveTo(5.6, 8.8);
            cr.LineTo(5.6, 15.2);
            cr.MoveTo(18.4, 8.8);
            cr.LineTo(18.4, 15.2);
        });
    }

    private static void DrawLog(Context cr, double[] c)
    {
        Shape(cr, c, 0.2, Main, () =>
        {
            cr.MoveTo(7.2, 7.0);
            cr.LineTo(17.4, 7.0);
            cr.CurveTo(17.4 + 2.4 * Kappa, 7.0, 19.8, 12 - 5.0 * Kappa, 19.8, 12);
            cr.CurveTo(19.8, 12 + 5.0 * Kappa, 17.4 + 2.4 * Kappa, 17.0, 17.4, 17.0);
            cr.LineTo(7.2, 17.0);
            cr.CurveTo(7.2 - 2.7 * Kappa, 17.0, 4.5, 12 + 5.0 * Kappa, 4.5, 12);
            cr.CurveTo(4.5, 12 - 5.0 * Kappa, 7.2 - 2.7 * Kappa, 7.0, 7.2, 7.0);
            cr.ClosePath();
        });
        Line(cr, c, Fine, () =>
        {
            Ellipse(cr, 7.2, 12.0, 1.7, 3.3);
            Ellipse(cr, 7.2, 12.0, 0.75, 1.5);
            cr.MoveTo(9.2, 9.4);
            cr.CurveTo(12.4, 8.6, 14.8, 10.2, 17.2, 9.3);
            cr.MoveTo(9.2, 14.6);
            cr.CurveTo(12.4, 15.4, 14.8, 13.8, 17.2, 14.7);
        });
        Shape(cr, c, 0.7, Fine, () => Ellipse(cr, 7.2, 12.0, 0.28, 0.28));
    }

    private static void DrawFruit(Context cr, double[] c)
    {
        Shape(cr, c, 0.22, Main, () =>
        {
            cr.MoveTo(12.0, 8.2);
            cr.CurveTo(7.4, 7.6, 4.4, 11.0, 4.8, 14.8);
            cr.CurveTo(5.2, 19.0, 8.4, 21.4, 12.0, 20.4);
            cr.CurveTo(15.6, 21.4, 18.8, 19.0, 19.2, 14.8);
            cr.CurveTo(19.6, 11.0, 16.6, 7.6, 12.0, 8.2);
            cr.ClosePath();
        });
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(10.4, 9.0);
            cr.CurveTo(11.2, 10.2, 12.8, 10.2, 13.6, 9.0);
            cr.MoveTo(10.6, 18.8);
            cr.CurveTo(11.4, 19.8, 12.6, 19.8, 13.4, 18.8);
            cr.MoveTo(7.2, 12.6);
            cr.CurveTo(7.6, 11.2, 9.0, 10.8, 10.0, 11.6);
        });
        Line(cr, c, Main, () =>
        {
            cr.MoveTo(12.1, 8.4);
            cr.CurveTo(12.6, 6.2, 13.6, 4.4, 14.8, 3.6);
        });
        Shape(cr, c, 0.24, Main, () => Leaf(cr, 13.6, 4.6, 19.0, 6.2, -1.9));
        Line(cr, c, Fine, () =>
        {
            cr.MoveTo(13.8, 4.8);
            cr.LineTo(18.0, 6.0);
        });
    }

    private static void DrawCompost(Context cr, double[] c)
    {
        Shape(cr, c, 0.16, Main, () => Quad(cr, 6.2, 9.0, 13.2, 12.4, 13.2, 19.4, 6.2, 16.0));
        Shape(cr, c, 0.22, Main, () => Quad(cr, 13.2, 12.4, 20.4, 9.2, 20.4, 16.2, 13.2, 19.4));
        Shape(cr, c, 0.3, Main, () => Quad(cr, 6.2, 9.0, 13.4, 5.4, 20.4, 9.2, 13.2, 12.4));
        Line(cr, c, Fine, () =>
        {
            Ellipse(cr, 11.0, 8.6, 0.7, 0.55);
            Ellipse(cr, 15.8, 8.8, 0.6, 0.45);
            Ellipse(cr, 9.8, 14.2, 0.65, 0.65);
            Ellipse(cr, 16.6, 13.4, 0.7, 0.6);
            Ellipse(cr, 17.2, 15.6, 0.45, 0.4);
        });
        Shape(cr, c, 0.24, Main, () => Leaf(cr, 13.4, 5.6, 16.8, 2.4, -1.5));
    }

    private static void DrawChance(Context cr, double[] c)
    {
        Line(cr, c, Main, () => Ellipse(cr, 7.3, 7.2, 3.2, 3.2));
        Line(cr, c, Main, () => Ellipse(cr, 16.7, 16.8, 3.2, 3.2));
        Line(cr, c, Main, () =>
        {
            cr.MoveTo(18.6, 5.2);
            cr.LineTo(5.4, 18.8);
        });
    }
}
