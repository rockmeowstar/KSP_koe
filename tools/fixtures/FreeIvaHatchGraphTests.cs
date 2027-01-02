using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Soe.Menu;

// Build with FreeIvaHatchGraph.cs. No Unity player or game assemblies.
// A ray intersecting all real discs on a path must survive every conservative bound.
internal static class TestPortal
{
    private static int assertions;
    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        assertions++;
    }

    private static HatchGraph Line(int count)
    {
        var g = new HatchGraph(count, 2 * (count - 1));
        for (int j = 0; j < count - 1; j++)
        {
            g.Link(2 * j, j, j + 1);
            g.Link(2 * j + 1, j + 1, j);
        }
        return g;
    }

    private static void Connections()
    {
        var line = Line(16);
        Check(line.Walk(0) == 16, "unknown doors must not occlude");
        line.Passages[6] = HatchWindow.Empty;
        Check(line.Walk(0) == 4 && line.Windows[3].Visible, "closed leaf remains in source");
        Check(line.Walk(4) == 16, "opposite approach uses its own leaf");
        line.Passages[7] = HatchWindow.Empty;
        Check(line.Walk(15) == 12 && !line.Windows[3].Visible, "other side");
        line.Passages[6] = line.Passages[7] = HatchWindow.Full;
        Check(line.Walk(0) == 16 && line.Walk(15) == 16, "reopen both directions");
        Check(line.Walk(-1) == -1 && line.Walk(16) == -1, "stale root");
        Check(Line(1).Walk(0) == 1, "single module");
        var cycle = new HatchGraph(6, 7);
        // The wider, later route 0-2-3-1 must re-queue 1, not lose the right-hand exit.
        cycle.Link(0, 0, 2);
        cycle.Link(1, 0, 1);
        cycle.Link(2, 2, 3);
        cycle.Link(3, 3, 1);
        cycle.Link(4, 1, 4);
        cycle.Link(5, 4, 0);
        cycle.Link(6, 0, 5);
        cycle.Passages[1] = new HatchWindow(-1, -.2f, -1, 1);
        cycle.Passages[4] = new HatchWindow(.25f, 1, -1, 1);
        cycle.Passages[6] = HatchWindow.Empty;
        Check(cycle.Walk(0) == 5 && cycle.Windows[4].Visible && !cycle.Windows[5].Visible, "multiple paths");
        cycle.Passages[0] = HatchWindow.Empty;
        Check(cycle.Walk(0) == 2, "previous room masks never leak");
        var near = HatchWindow.Project(0, 0, -.22f, .87f, 1, 1);
        Check(near.Left == -1 && near.Right == 1, "eye clips opening");
        Check(HatchWindow.Project(float.NaN, 0, 3, 1, 1, 1).Visible, "bad input stays visible");
        Check(!HatchWindow.Project(1, 1, -2, 1, 1, 1).Visible, "behind viewer");
        var yaw = HatchWindow.Project(0, 0, 6, .8f, 1, 1);
        Check(!yaw.Clip(HatchWindow.Project(7, 0, 6, .8f, 1, 1)).Visible, "right angle");
        Check(yaw.Clip(HatchWindow.Project(0, 0, 30, .8f, 1, 1)).Visible, "long axial view");
    }

    private static void Rays()
    {
        var rand = new Random(43031);
        var g = Line(16);
        for (int a = 0; a < 25000; a++)
        {
            double u = rand.NextDouble() * 2 - 1;
            double v = rand.NextDouble() * 2 - 1;
            float sx = (float)(.2 + 4 * rand.NextDouble());
            float sy = (float)(.4 + 6 * rand.NextDouble());
            for (int k = 0; k < 15; k++)
            {
                double z = .001 + 1.8 * k + rand.NextDouble();
                double dx = rand.NextDouble() - .5;
                double dy = rand.NextDouble() - .5;
                double dz = rand.NextDouble() - .5;
                float size = (float)(Math.Sqrt(dx * dx + dy * dy + dz * dz) + .0001);
                var e = HatchWindow.Project((float)(u * z / sx + dx), (float)(v * z / sy + dy),
                    (float)(z + dz), size, sx, sy);
                g.Passages[2 * k] = e;
                Check(e.Left <= u && u <= e.Right && e.Bottom <= v && v <= e.Top, "false negative in projection");
            }
            Check(g.Walk(0) == 16, "lost clear ray");
        }
    }

    private static void CheckPaths()
    {
        var rand = new Random(788);
        for (int n = 0; n < 1200; n++)
        {
            var graph = new HatchGraph(16, 38);
            int[] a = new int[38], b = new int[38];
            for (int k = 0; k < 38; k++)
            {
                graph.Link(k, a[k] = rand.Next(16), b[k] = rand.Next(16));
                float x = (float)rand.NextDouble(), y = (float)rand.NextDouble();
                graph.Passages[k] = new HatchWindow(x - .9f, x + .01f, y - .9f, y + .01f);
            }
            int start = rand.Next(16);
            int result = graph.Walk(start);
            if (result < 0) continue; // The caller draws everything on traversal overflow.
            for (int j = 0; j < 16; j++)
            {
                float u = (float)(rand.NextDouble() * 2 - 1), v = (float)(rand.NextDouble() * 2 - 1);
                int mask = 1 << start, old;
                do
                {
                    old = mask;
                    for (int e = 0; e < 38; e++)
                    {
                        var h = graph.Passages[e];
                        if (((mask >> a[e]) & 1) != 0 && h.Left <= u && h.Right >= u &&
                            h.Bottom <= v && h.Top >= v) mask |= 1 << b[e];
                    }
                } while (old != mask);
                for (int j2 = 0; j2 < 16; j2++)
                    Check(((mask >> j2) & 1) == 0 || graph.Windows[j2].Visible, "culled valid cyclic path");
            }
        }
    }

    private static int Main()
    {
        Connections();
        Rays();
        CheckPaths();
        Console.WriteLine("Hatch graph assertions: " + assertions);
        return 0;
    }
}
