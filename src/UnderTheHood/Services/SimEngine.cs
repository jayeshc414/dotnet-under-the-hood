using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>A rectangle on a simulation canvas (top-left corner and size).</summary>
public readonly record struct SimRect(double X, double Y, double W, double H)
{
    public double Cx => X + W / 2;
    public double Cy => Y + H / 2;
}

/// <summary>How one actor is drawn at one keyframe. <paramref name="Zone"/> is empty when it is placed by hand.</summary>
public sealed record SimActorView(SimActor Actor, bool Visible, string State, string Label, string Sub, string Tone, SimRect Box, string Zone = "");

public sealed record SimCounterView(SimCounter Counter, string Value, string Tone);

/// <summary>The folded state of a simulation at one keyframe, laid out for one canvas.</summary>
public sealed record SimFrame(
    int Index,
    string Caption,
    IReadOnlyList<SimActorView> Actors,
    IReadOnlyList<SimCounterView> Counters,
    IReadOnlyList<int> Lines,
    IReadOnlySet<string> Flow,
    IReadOnlySet<string> Focus);

/// <summary>Folds keyframes and lays actors out in zones. Pure, so it is easy to test.</summary>
public static class SimEngine
{
    public const double WideW = 1000, WideH = 620, TallW = 600, TallH = 820;
    public const double ZonePad = 10, ZoneHead = 30;

    private const double TallScale = TallW / WideW;
    private const double ZoneGap = 4;         // at least this much air between two boxes

    /// <summary>The zone's rectangle on the wide or tall canvas.</summary>
    public static SimRect ZoneRect(SimZone z, bool tall) =>
        !tall ? new(z.X, z.Y, z.W, z.H)
        : z.TW > 0 && z.TH > 0 ? new(z.TX, z.TY, z.TW, z.TH)
        : new(z.X * TallScale, z.Y * TallScale, z.W * TallScale, z.H * TallScale);

    /// <summary>The drawing size of an actor kind before it is fitted to a slot.</summary>
    public static (double W, double H) DefaultSize(string kind) => kind switch
    {
        "object" => (60, 40),
        "thread" => (120, 34),
        "request" => (40, 40),
        "message" => (50, 36),
        "token" => (34, 34),
        "lock" => (30, 36),
        "service" => (150, 60),
        "db" => (110, 64),
        "cache" => (120, 56),
        "user" => (40, 40),
        "note" => (200, 40),
        "label" => (80, 22),
        "line" => (2000, 26),
        _ => (60, 36),
    };

    /// <summary>Font sizes on each canvas. The tall canvas is drawn at about 0.6 scale on a phone, so its type is larger.</summary>
    public static double ZoneLabelSize(bool tall) => tall ? 20 : 16;
    public static double ZoneSubSize(bool tall) => tall ? 16 : 13;

    /// <summary>Whether a zone's subtitle fits beside its label (and icon) in a zone this wide.</summary>
    public static bool SubFits(SimZone z, double width, bool tall) =>
        z.Sub.Length > 0
        && SimText.Ems(z.Label) * ZoneLabelSize(tall) + SimText.Ems(z.Sub) * ZoneSubSize(tall) + (z.Icon.Length > 0 ? 24 : 0) + 38 <= width;

    /// <summary>The page inside a browser window: everything under its address bar.</summary>
    public static SimRect PageRect(SimZone z, bool tall)
    {
        var r = ZoneRect(z, tall);
        return new(r.X + 1, r.Y + ZoneHead, r.W - 2, r.H - ZoneHead - 1);
    }

    /// <summary>The height of a timeline's ruler, of a row's title and of one line of marks.</summary>
    public static double RulerH(SimAxis axis, bool tall) => axis.Step > 0 ? tall ? 30 : 24 : 8;
    public static double RowTitleH(SimAxis axis, bool tall) => axis.Rows.Count > 0 ? tall ? 24 : 19 : 0;
    public static double MarkH(bool tall) => tall ? 24 : 20;

    /// <summary>The part of a timeline zone that time runs across, under its ruler.</summary>
    public static SimRect AxisRect(SimZone z, bool tall)
    {
        var r = ZoneRect(z, tall);
        var top = ZoneHead + RulerH(z.Axis!, tall);
        return new(r.X + 14, r.Y + top, r.W - 28, r.H - top - 6);
    }

    /// <summary>Where a moment falls on a timeline.</summary>
    public static double AxisX(SimZone z, double at, bool tall)
    {
        var (area, axis) = (AxisRect(z, tall), z.Axis!);
        return area.X + (at - axis.From) / (axis.To - axis.From) * area.W;
    }

    public static double AxisRowH(SimZone z, bool tall) => tall && z.TCellH > 0 ? z.TCellH : z.CellH;

    /// <summary>The rectangle of a stretch of time in one row of a timeline. Very short ones are drawn 3 wide, so they can be seen.</summary>
    public static SimRect SpanRect(SimZone z, int row, IReadOnlyList<double> span, bool tall)
    {
        var area = AxisRect(z, tall);
        var (rowH, title) = (AxisRowH(z, tall), RowTitleH(z.Axis!, tall));
        var x = AxisX(z, span[0], tall);
        var end = AxisX(z, span[0] + (span.Count > 1 ? span[1] : 0), tall);
        return new(x, area.Y + row * rowH + title, Math.Max(3, end - x - 1), rowH - title - 5);
    }

    /// <summary>The line of a mark: from the top of the rows down to its line of text.</summary>
    public static SimRect MarkRect(SimZone z, int line, double at, bool tall)
    {
        var area = AxisRect(z, tall);
        return new(AxisX(z, at, tall) - 1, area.Y, 2, area.H - (Math.Max(1, z.Axis!.Marks) - line - 1) * MarkH(tall));
    }

    /// <summary>The rectangle of slot <paramref name="slot"/> inside a zone.</summary>
    public static SimRect SlotRect(SimZone z, int slot, bool tall)
    {
        var r = ZoneRect(z, tall);
        var scale = tall && z.TW <= 0 ? TallScale : 1;
        var cw = (tall && z.TCellW > 0 ? z.TCellW : z.CellW) * scale;
        var ch = (tall && z.TCellH > 0 ? z.TCellH : z.CellH) * scale;
        var top = ZoneHead + z.Lead * scale;
        // A slot is never bigger than the zone, so one wide actor still fits on the narrow canvas.
        var innerW = Math.Max(20, r.W - 2 * ZonePad);
        var innerH = Math.Max(20, r.H - top - ZonePad);
        (cw, ch) = (Math.Min(cw, innerW), Math.Min(ch, innerH));
        int col, row;
        if (z.Layout == "column")
        {
            var rows = Math.Max(1, (int)Math.Floor(innerH / ch));
            row = slot % rows;
            col = slot / rows;
        }
        else
        {
            var cols = Math.Max(1, (int)Math.Floor(innerW / cw));
            col = slot % cols;
            row = slot / cols;
        }
        return new(r.X + ZonePad + col * cw, r.Y + top + row * ch, cw, ch);
    }

    /// <summary>The simulation at keyframe <paramref name="index"/>, laid out for the wide or tall canvas.</summary>
    public static SimFrame At(SimSpec spec, int index, bool tall)
    {
        index = Math.Clamp(index, 0, Math.Max(0, spec.Keys.Count - 1));
        var zones = spec.Zones.ToDictionary(z => z.Id, StringComparer.Ordinal);

        var states = new Dictionary<string, SimState>(StringComparer.Ordinal);
        var counters = spec.Counters.ToDictionary(c => c.Id, c => (c.Value, c.Tone), StringComparer.Ordinal);
        IReadOnlyList<int> lines = [];
        for (var k = 0; k <= index && k < spec.Keys.Count; k++)
        {
            var key = spec.Keys[k];
            foreach (var (id, s) in key.Set)
            {
                states[id] = states.TryGetValue(id, out var prev) ? Merge(prev, s) : s;
            }
            foreach (var (id, v) in key.Counters)
            {
                if (counters.TryGetValue(id, out var c)) { counters[id] = (v, c.Tone); }
            }
            foreach (var (id, t) in key.Tones)
            {
                if (counters.TryGetValue(id, out var c)) { counters[id] = (c.Value, t); }
            }
            if (key.Lines is not null) { lines = key.Lines; }
        }

        var actors = new List<SimActorView>(spec.Actors.Count);
        foreach (var a in spec.Actors)
        {
            var seen = states.TryGetValue(a.Id, out var st);
            // Not on stage yet: draw it hidden where it will first appear, so it fades in in place.
            st ??= FirstState(spec, a.Id) ?? new SimState();
            var state = st.State ?? "live";
            var visible = seen && state != "gone";
            actors.Add(new SimActorView(a, visible, state, st.Label ?? a.Label, st.Sub ?? a.Sub, st.Tone ?? a.Tone, Place(a, st, zones, tall), st.In ?? ""));
        }

        var key0 = spec.Keys.Count > 0 ? spec.Keys[index] : new SimKey();
        return new SimFrame(
            index,
            key0.Caption,
            actors,
            spec.Counters.Select(c => new SimCounterView(c, counters[c.Id].Value, counters[c.Id].Tone)).ToList(),
            lines,
            new HashSet<string>(key0.Flow, StringComparer.Ordinal),
            new HashSet<string>(key0.Focus, StringComparer.Ordinal));
    }

    /// <summary>The box of a zone or actor, for drawing a link. Give the fit the frame was mapped with, so zones match it.</summary>
    public static SimRect? Anchor(SimSpec spec, SimFrame frame, string id, bool tall, SimFit? fit = null)
    {
        if (spec.Zones.FirstOrDefault(z => z.Id == id) is { } zone)
        {
            var r = ZoneRect(zone, tall);
            return fit?.Map(r) ?? r;
        }
        // A link to an actor shows only while the actor is on stage.
        return frame.Actors.FirstOrDefault(a => a.Actor.Id == id) is { Visible: true } a ? a.Box : null;
    }

    /// <summary>A straight link between two rectangles, trimmed to their edges.</summary>
    public static (double X1, double Y1, double X2, double Y2) LinkLine(SimRect a, SimRect b)
    {
        var (x1, y1) = Edge(a, b.Cx, b.Cy);
        var (x2, y2) = Edge(b, a.Cx, a.Cy);
        return (x1, y1, x2, y2);
    }

    private static (double, double) Edge(SimRect r, double tx, double ty)
    {
        var dx = tx - r.Cx;
        var dy = ty - r.Cy;
        if (dx == 0 && dy == 0) { return (r.Cx, r.Cy); }
        var sx = dx == 0 ? double.PositiveInfinity : (r.W / 2 + 4) / Math.Abs(dx);
        var sy = dy == 0 ? double.PositiveInfinity : (r.H / 2 + 4) / Math.Abs(dy);
        var s = Math.Min(sx, sy);
        return (r.Cx + dx * s, r.Cy + dy * s);
    }

    private static SimState Merge(SimState a, SimState b) => new()
    {
        // A new zone without a slot means slot 0; free coordinates clear the zone.
        In = b.X is not null || b.Y is not null ? b.In : b.In ?? a.In,
        Slot = b.In is not null ? b.Slot ?? 0 : b.Slot ?? a.Slot,
        X = b.In is not null ? b.X : b.X ?? a.X,
        Y = b.In is not null ? b.Y : b.Y ?? a.Y,
        TX = b.In is not null ? b.TX : b.TX ?? a.TX,
        TY = b.In is not null ? b.TY : b.TY ?? a.TY,
        Box = b.Box ?? a.Box,
        Span = b.Span ?? a.Span,
        State = b.State ?? a.State,
        Label = b.Label ?? a.Label,
        Sub = b.Sub ?? a.Sub,
        Tone = b.Tone ?? a.Tone,
    };

    private static SimState? FirstState(SimSpec spec, string id)
    {
        foreach (var k in spec.Keys)
        {
            if (k.Set.TryGetValue(id, out var s)) { return s; }
        }
        return null;
    }

    private static SimRect Place(SimActor a, SimState st, Dictionary<string, SimZone> zones, bool tall)
    {
        var (dw, dh) = DefaultSize(a.Kind);
        var w = tall && a.TW > 0 ? a.TW : a.W > 0 ? a.W : dw;
        var h = tall && a.TH > 0 ? a.TH : a.H > 0 ? a.H : dh;
        if (st.In is { } zid && zones.TryGetValue(zid, out var zone))
        {
            if (zone.Look == "window" && st.Box is { Count: 4 } box)
            {
                var page = PageRect(zone, tall);
                var k = page.W / zone.PageW;
                return new SimRect(page.X + box[0] * k, page.Y + box[1] * k, box[2] * k, box[3] * k);
            }
            if (zone.Axis is not null && st.Span is { Count: > 0 } span)
            {
                return a.Kind == "mark" ? MarkRect(zone, st.Slot ?? 0, span[0], tall) : SpanRect(zone, st.Slot ?? 0, span, tall);
            }
            var cell = SlotRect(zone, st.Slot ?? 0, tall);
            // Actors may grow a little on the tall canvas, where everything is drawn smaller.
            var grow = tall && zone.TW > 0 && a.TW <= 0 ? 1.2 : 1;
            w = Math.Min(w * grow, cell.W - 6);
            h = Math.Min(h * grow, cell.H - 6);
            return new SimRect(cell.Cx - w / 2, cell.Cy - h / 2, w, h);
        }
        var cx = tall ? st.TX ?? (st.X ?? WideW / 2) * TallScale : st.X ?? WideW / 2;
        var cy = tall ? st.TY ?? (st.Y ?? WideH / 2) * TallScale : st.Y ?? WideH / 2;
        return new SimRect(cx - w / 2, cy - h / 2, w, h);
    }

    /// <summary>A text version of one keyframe for screen readers and reduced motion.</summary>
    public static string Describe(SimSpec spec, SimFrame frame)
    {
        var parts = new List<string> { $"Step {frame.Index + 1} of {spec.Keys.Count}: {InlineText.Plain(frame.Caption)}" };
        if (frame.Counters.Count > 0)
        {
            parts.Add(string.Join(", ", frame.Counters.Select(c => $"{c.Counter.Label} {c.Value}")));
        }
        return string.Join(". ", parts);
    }

    /// <summary>Everything wrong with a simulation, for the content tests. Empty when it is valid.</summary>
    public static IReadOnlyList<string> Validate(SimSpec spec)
    {
        var errors = new List<string>();
        void Check(bool ok, string message) { if (!ok) { errors.Add(message); } }

        Check(spec.Model.Length == 0 || SimModels.Has(spec.Model), $"unknown model '{spec.Model}'");
        spec = SimModels.Resolve(spec);

        Check(!string.IsNullOrWhiteSpace(spec.Title), "sim has no title");
        Check(SimSpec.Sources.Contains(spec.Source), $"unknown source '{spec.Source}'");
        Check(spec.Keys.Count >= 2, "sim needs at least two keyframes");
        Check(CodeHighlighter.Languages.Contains(spec.Lang), $"unknown language '{spec.Lang}'");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in spec.Zones.Select(z => z.Id).Concat(spec.Actors.Select(a => a.Id)).Concat(spec.Links.Select(l => l.Id)))
        {
            Check(!string.IsNullOrWhiteSpace(id), "an id is empty");
            Check(ids.Add(id), $"duplicate id '{id}'");
        }
        Check(spec.Counters.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() == spec.Counters.Count, "duplicate counter id");

        foreach (var z in spec.Zones)
        {
            Check(SimZone.Layouts.Contains(z.Layout), $"zone '{z.Id}' has unknown layout '{z.Layout}'");
            Check(DiagramElement.Tones.Contains(z.Tone), $"zone '{z.Id}' has unknown tone '{z.Tone}'");
            Check(z.CellW >= 20 && z.CellH >= 20 && (z.TCellW is 0 or >= 20) && (z.TCellH is 0 or >= 20), $"zone '{z.Id}' has cells smaller than 20");
            Check(z.Lead >= 0, $"zone '{z.Id}' has a negative lead");
            Check(z.Icon.Length == 0 || SimIcons.Has(z.Icon), $"zone '{z.Id}' has unknown icon '{z.Icon}'");
            Check(SimZone.Looks.Contains(z.Look), $"zone '{z.Id}' has unknown look '{z.Look}'");
            Check(z.PageW > 0, $"zone '{z.Id}' has a page without a width");
            if (z.Axis is { } axis)
            {
                Check(axis.To > axis.From && axis.Step >= 0, $"zone '{z.Id}' has a bad time axis");
                foreach (var tall in new[] { false, true })
                {
                    var need = Math.Max(1, axis.Rows.Count) * AxisRowH(z, tall) + axis.Marks * MarkH(tall);
                    Check(need <= AxisRect(z, tall).H + 1, $"zone '{z.Id}' has rows that need {need:0} of {AxisRect(z, tall).H:0} on the {(tall ? "tall" : "wide")} canvas");
                }
            }
            foreach (var tall in new[] { false, true })
            {
                var r = ZoneRect(z, tall);
                var (cw, ch) = tall ? (TallW, TallH) : (WideW, WideH);
                Check(r.W > 0 && r.H > 0 && r.X >= 0 && r.Y >= 0 && r.X + r.W <= cw + 0.5 && r.Y + r.H <= ch + 0.5,
                    $"zone '{z.Id}' is outside the {(tall ? "tall" : "wide")} canvas");
                // Two boxes on top of each other hide the edge, and often the last label, of the lower one.
                foreach (var other in spec.Zones.TakeWhile(o => o != z))
                {
                    var o = ZoneRect(other, tall);
                    Check(r.X >= o.X + o.W + ZoneGap || o.X >= r.X + r.W + ZoneGap || r.Y >= o.Y + o.H + ZoneGap || o.Y >= r.Y + r.H + ZoneGap,
                        $"zones '{other.Id}' and '{z.Id}' overlap or touch on the {(tall ? "tall" : "wide")} canvas");
                }
            }
        }

        var zoneIds = spec.Zones.Select(z => z.Id).ToHashSet(StringComparer.Ordinal);
        var actorIds = spec.Actors.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var linkIds = spec.Links.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var counterIds = spec.Counters.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var a in spec.Actors)
        {
            Check(SimActor.Kinds.Contains(a.Kind), $"actor '{a.Id}' has unknown kind '{a.Kind}'");
            Check(DiagramElement.Tones.Contains(a.Tone), $"actor '{a.Id}' has unknown tone '{a.Tone}'");
            Check(a.Icon.Length == 0 || SimIcons.Has(a.Icon), $"actor '{a.Id}' has unknown icon '{a.Icon}'");
        }
        foreach (var l in spec.Links)
        {
            Check(zoneIds.Contains(l.From) || actorIds.Contains(l.From), $"link '{l.Id}' starts at unknown '{l.From}'");
            Check(zoneIds.Contains(l.To) || actorIds.Contains(l.To), $"link '{l.Id}' ends at unknown '{l.To}'");
            Check(DiagramElement.Tones.Contains(l.Tone), $"link '{l.Id}' has unknown tone '{l.Tone}'");
        }

        var codeLines = spec.Code.Length == 0 ? 0 : spec.Code.Split('\n').Length;
        for (var k = 0; k < spec.Keys.Count; k++)
        {
            var key = spec.Keys[k];
            var at = $"keyframe {k + 1}";
            Check(!string.IsNullOrWhiteSpace(key.Caption), $"{at} has no caption");
            Check(key.Ms is >= 200 and <= 15000, $"{at} holds for {key.Ms} ms (200 to 15,000)");
            foreach (var (id, s) in key.Set)
            {
                Check(actorIds.Contains(id), $"{at} sets unknown actor '{id}'");
                Check(s.In is null || zoneIds.Contains(s.In), $"{at} puts '{id}' in unknown zone '{s.In}'");
                Check(s.Slot is null or >= 0, $"{at} gives '{id}' a negative slot");
                Check(s.State is null || SimState.States.Contains(s.State), $"{at} gives '{id}' unknown state '{s.State}'");
                Check(s.Tone is null || DiagramElement.Tones.Contains(s.Tone), $"{at} gives '{id}' unknown tone '{s.Tone}'");
                Check(s.Box is null or { Count: 4 } && s.Box?.Skip(2).All(v => v > 0) != false, $"{at} gives '{id}' a box that isn't left, top, width and height");
                Check(s.Span is null or { Count: 1 or 2 } && s.Span?.Skip(1).All(v => v >= 0) != false, $"{at} gives '{id}' a span that isn't a start and a duration");
            }
            foreach (var id in key.Counters.Keys.Concat(key.Tones.Keys))
            {
                Check(counterIds.Contains(id), $"{at} updates unknown counter '{id}'");
            }
            foreach (var t in key.Tones.Values)
            {
                Check(StageMetric.Tones.Contains(t), $"{at} uses unknown counter tone '{t}'");
            }
            foreach (var id in key.Flow) { Check(linkIds.Contains(id), $"{at} flows unknown link '{id}'"); }
            foreach (var id in key.Focus) { Check(zoneIds.Contains(id), $"{at} focuses unknown zone '{id}'"); }
            foreach (var line in key.Lines ?? []) { Check(line >= 1 && line <= codeLines, $"{at} highlights line {line}, outside the code"); }
        }

        // Every actor must be placed inside the canvas whenever it is on stage.
        for (var k = 0; k < spec.Keys.Count; k++)
        {
            foreach (var tall in new[] { false, true })
            {
                var (cw, ch) = tall ? (TallW, TallH) : (WideW, WideH);
                var taken = new HashSet<(string, double, double)>();
                var spans = new List<(string Id, string Zone, double Row, double From, double To)>();
                foreach (var a in At(spec, k, tall).Actors.Where(a => a.Visible))
                {
                    var b = a.Box;
                    Check(b.X >= -0.5 && b.Y >= -0.5 && b.X + b.W <= cw + 0.5 && b.Y + b.H <= ch + 0.5,
                        $"keyframe {k + 1}: actor '{a.Actor.Id}' is outside the {(tall ? "tall" : "wide")} canvas");
                    if (a.Zone.Length == 0 || spec.Zones.FirstOrDefault(z => z.Id == a.Zone) is not { } zone) { continue; }
                    var r = ZoneRect(zone, tall);
                    Check(b.X >= r.X - 0.5 && b.Y >= r.Y - 0.5 && b.X + b.W <= r.X + r.W + 0.5 && b.Y + b.H <= r.Y + r.H + 0.5,
                        $"keyframe {k + 1}: actor '{a.Actor.Id}' spills out of zone '{zone.Id}' on the {(tall ? "tall" : "wide")} canvas");
                    // Things on a page may overlap (a pointer over a button); a row of a timeline does one thing at a time.
                    if (zone.Look == "window" || a.Actor.Kind == "mark") { continue; }
                    if (zone.Axis is not null)
                    {
                        // Three units of width stand for "very short", so neighbours may touch by that much.
                        var clash = spans.FirstOrDefault(o => o.Zone == zone.Id && o.Row == b.Y && b.X + 3 < o.To && o.From + 3 < b.X + b.W);
                        Check(clash.Id is null, $"keyframe {k + 1}: '{a.Actor.Id}' and '{clash.Id}' overlap in a row of '{zone.Id}' on the {(tall ? "tall" : "wide")} canvas");
                        spans.Add((a.Actor.Id, zone.Id, b.Y, b.X, b.X + b.W));
                        continue;
                    }
                    Check(taken.Add((a.Zone, b.Cx, b.Cy)), $"keyframe {k + 1}: actor '{a.Actor.Id}' sits on top of another one in zone '{zone.Id}' on the {(tall ? "tall" : "wide")} canvas");
                }
            }
        }

        if (spec.Predict is { } p)
        {
            Check(!string.IsNullOrWhiteSpace(p.Prompt), "prediction has no prompt");
            Check(p.Options.Count is >= 2 and <= 5, "prediction needs 2 to 5 options");
            Check(p.Answer >= 0 && p.Answer < p.Options.Count, "prediction answer is out of range");
            Check(p.RevealAt == -1 || (p.RevealAt >= 0 && p.RevealAt < spec.Keys.Count), "prediction reveals at an unknown keyframe");
        }

        foreach (var s in spec.Sliders)
        {
            Check(s.Min < s.Max && s.Value >= s.Min && s.Value <= s.Max && s.Step > 0, $"slider '{s.Id}' has a bad range");
        }
        Check(spec.Sliders.Count == 0 || SimModels.Has(spec.Model), $"sliders need a known model, not '{spec.Model}'");
        return errors;
    }
}
