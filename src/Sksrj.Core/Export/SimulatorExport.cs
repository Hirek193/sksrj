// SKSRJ Timetable generator
// Copyright (C) 2026 Oskar Jagodziński
//
// This program is free software: you can redistribute it and/or modify it under the terms of
// the GNU General Public License as published by the Free Software Foundation, either version 3
// of the License, or (at your option) any later version, together with the additional terms
// under Section 7 of that License (see the files LICENSE and ADDITIONAL_TERMS).
// This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY;
// without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
//
// Based on SKSRJ Timetable generator originally created by Oskar Jagodziński.
// Original source: https://github.com/Hirek193/sksrj

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Sksrj.Core.Engine;
using Sksrj.Core.Layout;
using Sksrj.Core.Model;
using Sksrj.Core.Util;

namespace Sksrj.Core.Export;

/// <summary>
/// Eksport karty do pliku JSON czytanego przez symulator MaSzyna (opis formatu: docs/format-symulatora.md).
/// Plik zawiera dane potrzebne do zaliczania posterunków oraz gotowy rysunek karty do przewijania.
/// </summary>
public static class SimulatorExport
{
    public const string Extension = ".json";
    public const string Format = "sksrj-timetable";
    public const int Version = 1;
    /// <summary>Nazwa w symulatorze oznaczająca punkt, który jest tylko w karcie.</summary>
    public const string CardOnly = "-";
    /// <summary>Najwięcej posterunków, ile mieści rozkład w symulatorze.</summary>
    public const int MaxStations = 100;

    /// <summary>Pusty margines u góry strony karty, pomijany w symulatorze.</summary>
    private const double TopMargin = 20;

    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public sealed record Result(string Json, List<string> Warnings);

    /// <summary>Nazwa rozkładu w symulatorze (bez rozszerzenia): podana w karcie albo rodzaj i numer pociągu.</summary>
    public static string FileName(Timetable t)
    {
        var name = string.IsNullOrWhiteSpace(t.SimName) ? $"{t.TrainCategory}{t.TrainNumber}" : t.SimName;
        var bad = Path.GetInvalidFileNameChars();
        return string.Concat(name.Where(c => !char.IsWhiteSpace(c)).Select(c => c == '/' || bad.Contains(c) ? '_' : c));
    }

    private static string TrainName(Timetable t)
    {
        var name = string.Concat($"{t.TrainCategory}{t.TrainNumber}".Where(c => !char.IsWhiteSpace(c)));
        return name.Length > 0 ? name : FileName(t);
    }

    public static Result Build(TimetableProject project, Timetable t, ITextMeasurer m)
    {
        var strip = TimetableLayout.BuildStrip(t, project.Print, m)
                    ?? throw new InvalidOperationException("Karta nie ma posterunków.");
        var warnings = new List<string>(strip.Warnings);
        var g = RouteGeometry.Build(t);

        var pages = new JsonArray { Page(strip.Page, m, TimetableLayout.Strip.HeaderHeight - TopMargin, TopMargin) };
        if (project.Print.IncludeRestrictionList && t.Points.Count >= 2)
        {
            var list = RunTimeCalculator.MatchRestrictions(t, g, RestrictionTools.Effective(project));
            foreach (var p in RestrictionTools.ListPages(t, list, m, 2, project.Print)) pages.Add(Page(p, m, 0, 0));
        }
        var stations = Stations(project, t, g, strip, warnings);
        if (stations.Count > MaxStations)
            warnings.Add($"Rozkład ma {stations.Count} posterunków, a symulator czyta najwyżej {MaxStations} – oznacz część z nich jako „{CardOnly}” (tylko w karcie).");

        var root = new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["generator"] = $"{AppInfo.Name} {AppInfo.Version}",
            ["train"] = Train(t),
            ["stations"] = stations,
            ["card"] = pages,
        };
        return new Result(root.ToJsonString(Options), warnings.Distinct().ToList());
    }

    // ================================================================= dane pociągu
    private static JsonObject Train(Timetable t)
    {
        var first = t.Points.FirstOrDefault();
        var from = string.IsNullOrWhiteSpace(t.RelationFrom) ? first?.Name : t.RelationFrom;
        var to = string.IsNullOrWhiteSpace(t.RelationTo) ? t.Points.LastOrDefault()?.Name : t.RelationTo;
        return new JsonObject
        {
            // nazwa pociągu na tablicach i ekranach – numer pociągu, nie nazwa pliku
            ["name"] = TrainName(t),
            ["category"] = (t.TrainCategory ?? "").Trim(),
            ["from"] = (from ?? "").Trim(),
            ["to"] = (to ?? "").Trim(),
            ["brakePercent"] = Number(first?.BrakePercent),
            ["engine"] = (first?.Loco1 ?? "").Trim(),
            ["load"] = Number(first?.LocoLoad),
        };
    }

    // ================================================================= posterunki
    private static JsonArray Stations(TimetableProject project, Timetable t, RouteGeometry g, TimetableLayout.Strip strip, List<string> warnings)
    {
        var res = new JsonArray();
        var times = PassTimes(t, g);
        double vmax = 0, prevVmax = 0, prevS = 0;
        for (var i = 0; i < t.Points.Count; i++)
        {
            var p = t.Points[i];
            var node = project.Scenery.Node(p.NodeId);
            // Vmax pociągu obowiązuje od posterunku, przy którym ją podano; na dojazd do niego – jeszcze poprzednia
            if (Number(p.Vmax) > 0) vmax = Number(p.Vmax);
            var simName = Pick(p.SimName, node?.SimName);
            if (simName == CardOnly) continue;
            var name = (p.Name ?? "").Trim();
            if (simName.Length == 0) simName = name;
            if (simName.Length == 0)
            {
                warnings.Add($"Posterunek nr {i + 1} (km {p.Km}) nie ma nazwy – pominięto go w danych symulatora.");
                continue;
            }

            var s = g.PointS[i];
            var last = i == t.Points.Count - 1;
            var stop = i == 0 || last || p.Stop;
            ClockTime? arr = ClockTime.TryParse(p.Arrival, out var a) ? a : null;
            ClockTime? dep = ClockTime.TryParse(p.Departure, out var d) ? d : null;
            if (stop) { arr ??= dep; dep ??= arr; }
            else { dep ??= arr ?? times[i]; arr = null; }
            if (dep == null) warnings.Add($"Posterunek „{name}” nie ma godziny – symulator nie policzy na nim opóźnienia.");

            Num.TryParseFirstKm(p.Km, out var km);
            var speed = MaxSpeed(g, prevS, s, prevVmax > 0 ? prevVmax : vmax);
            var single = p.TracksToNext == TrackCount.Single || (!last && g.SingleAt((s + g.PointS[i + 1]) / 2));
            var (top, bottom) = RowOf(strip, i);
            var o = new JsonObject
            {
                ["name"] = name.Length > 0 ? name : simName,
                ["stopPoint"] = simName,
                ["km"] = R(km),
                ["tracks"] = single ? 1 : 2,
                ["stop"] = stop,
                ["ware"] = Array(Ware(p, Pick(p.SimTags, node?.SimTags))),
                ["top"] = R(top - TopMargin),
                ["bottom"] = R(bottom - TopMargin),
            };
            if (speed > 0) o["vmax"] = R(speed);
            if (arr is { } at) o["arrival"] = Minutes(at);
            if (dep is { } dt) o["departure"] = Minutes(dt);
            res.Add(o);
            prevS = s; prevVmax = vmax;
        }
        return res;
    }

    private static string Pick(string? own, string? node) => !string.IsNullOrWhiteSpace(own) ? own.Trim() : (node ?? "").Trim();

    /// <summary>Wyposażenie posterunku jak w drugim wierszu rozkładu tekstowego: rodzaj, postój, skróty i oznaczenia symulatora.</summary>
    private static IEnumerable<string> Ware(RoutePoint p, string simTags) =>
        new[] { p.TypeSuffix, p.StopKinds, p.Abbreviations, simTags }
            .SelectMany(x => (x ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            .Select(x => string.Concat(x.Where(c => !char.IsWhiteSpace(c))))
            .Where(x => x.Length > 0)
            .Distinct();

    /// <summary>Wiersz karty posterunku; posterunek pominięty w karcie – zerowa wysokość na granicy następnego wiersza.</summary>
    private static (double Top, double Bottom) RowOf(TimetableLayout.Strip strip, int index)
    {
        if (strip.Rows.TryGetValue(index, out var row)) return row;
        var next = strip.Rows.Where(r => r.Key > index).OrderBy(r => r.Key).First().Value.Top;
        return (next, next);
    }

    /// <summary>Największa prędkość dopuszczalna na szlaku [s0, s1], nie większa od Vmax pociągu.</summary>
    private static double MaxSpeed(RouteGeometry g, double s0, double s1, double vmax)
    {
        if (g.Segments.Count == 0) return vmax;
        var v = g.Segments.Where(x => x.S1 > s0 + 1e-6 && x.S0 < s1 - 1e-6).Select(x => x.TrainSpeed).DefaultIfEmpty(g.SpeedAt(s0)).Max();
        return vmax > 0 ? Math.Min(v, vmax) : v;
    }

    /// <summary>Godziny przejazdu; brakujące (np. na pominiętych przystankach) wyznaczone z drogi między sąsiednimi posterunkami.</summary>
    private static ClockTime?[] PassTimes(Timetable t, RouteGeometry g)
    {
        var n = t.Points.Count;
        ClockTime? At(int i, bool leaving)
        {
            var p = t.Points[i];
            if (ClockTime.TryParse(leaving ? p.Departure : p.Arrival, out var own)) return own;
            return ClockTime.TryParse(leaving ? p.Arrival : p.Departure, out var other) ? other : null;
        }
        var res = new ClockTime?[n];
        for (var i = 0; i < n; i++)
        {
            res[i] = At(i, true);
            if (res[i] != null) continue;
            int a = i - 1, b = i + 1;
            while (a >= 0 && At(a, true) == null) a--;
            while (b < n && At(b, false) == null) b++;
            if (a < 0 || b >= n) continue;
            var length = g.PointS[b] - g.PointS[a];
            var part = length > 1e-9 ? (g.PointS[i] - g.PointS[a]) / length : 0.5;
            var from = At(a, true)!.Value;
            res[i] = from + new Duration((int)Math.Round((At(b, false)!.Value - from).Tenths * part));
        }
        return res;
    }

    /// <summary>Godzina jako minuty od północy.</summary>
    private static double Minutes(ClockTime c) => (c.Tenths % 14400 + 14400) % 14400 / 10.0;

    private static double Number(string? s) =>
        double.TryParse((s ?? "").Trim().TrimEnd('%').Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    // ================================================================= rysunek
    private static double R(double v) => Math.Round(v, 3);

    private static JsonArray Array<T>(IEnumerable<T> values) => new(values.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());

    private static JsonObject Page(PageDrawing page, ITextMeasurer m, double header, double dy)
    {
        var ops = new JsonArray();
        foreach (var op in page.Ops) ops.Add((JsonNode)Op(op, m, dy));
        // strona wykazu ostrzeżeń bywa w większości pusta – wysokość do ostatniego elementu
        var bottom = page.Ops.Count == 0 ? 0 : page.Ops.Max(Bottom) + 14;
        return new JsonObject { ["width"] = R(page.Width), ["height"] = R(Math.Min(page.Height, bottom) - dy), ["header"] = R(header), ["ops"] = ops };
    }

    private static JsonArray Op(DrawOp op, ITextMeasurer m, double dy) => op switch
    {
        LineOp l => new JsonArray("line", R(l.X1), R(l.Y1 - dy), R(l.X2), R(l.Y2 - dy), R(l.Width), l.Color.Hex),
        FillRectOp r => new JsonArray("rect", R(r.X), R(r.Y - dy), R(r.W), R(r.H), r.Color.Hex),
        PolygonOp p => new JsonArray("polygon", Array(p.Points.SelectMany(x => new[] { R(x.X), R(x.Y - dy) })), p.Color.Hex),
        TextOp x => new JsonArray("text", R(x.X), R(x.Y - dy), R(m.Width(x.Text, x.Font)), R(x.Font.Size), (x.Font.Bold ? "b" : "") + (x.Font.Italic ? "i" : "") + (x.Clock ? "t" : ""), x.Text, x.Color.Hex),
        _ => throw new NotSupportedException($"Element karty nieobsługiwany w eksporcie do symulatora: {op.GetType().Name}"),
    };

    private static double Bottom(DrawOp op) => op switch
    {
        LineOp l => Math.Max(l.Y1, l.Y2),
        FillRectOp r => r.Y + r.H,
        PolygonOp p => p.Points.Max(x => x.Y),
        TextOp t => t.Y + t.Font.Size * 0.25,
        _ => 0,
    };
}
