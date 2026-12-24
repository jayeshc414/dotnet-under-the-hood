using System.Globalization;
using UnderTheHood.Models;

namespace UnderTheHood.Services;

/// <summary>
/// Small formula models that build a simulation's timeline from slider values, so a learner can change a number and
/// watch the result. Each model is tested against the measured run at its default settings, and the stage labels
/// its numbers as a model.
/// </summary>
public static class SimModels
{
    private static readonly Dictionary<string, Func<IReadOnlyDictionary<string, double>, SimSpec>> Models = new(StringComparer.Ordinal)
    {
        ["retry-amplification"] = RetryAmplification,
    };

    public static bool Has(string name) => Models.ContainsKey(name);

    /// <summary>The spec with its model's zones, actors and keyframes filled in for the given slider values (defaults when null).</summary>
    public static SimSpec Resolve(SimSpec spec, IReadOnlyDictionary<string, double>? values = null)
    {
        if (!Models.TryGetValue(spec.Model, out var build)) { return spec; }
        var v = spec.Sliders.ToDictionary(s => s.Id, s => values is not null && values.TryGetValue(s.Id, out var x) ? Math.Clamp(x, s.Min, s.Max) : s.Value, StringComparer.Ordinal);
        var built = build(v);
        return spec with
        {
            Source = "model",
            Zones = built.Zones,
            Actors = built.Actors,
            Links = built.Links,
            Counters = built.Counters,
            Keys = built.Keys,
        };
    }

    /// <summary>The number of calls that reach the bottom dependency when <paramref name="retryingLayers"/> layers each make <paramref name="attempts"/> attempts.</summary>
    public static long RetryCalls(int attempts, int retryingLayers) => (long)Math.Pow(attempts, retryingLayers);

    /// <summary>
    /// A gateway, two services and a database that is down. Each retrying layer makes <c>attempts</c> attempts for every
    /// call it receives, so calls multiply on the way down.
    /// </summary>
    private static SimSpec RetryAmplification(IReadOnlyDictionary<string, double> v)
    {
        var attempts = (int)Math.Round(v.GetValueOrDefault("attempts", 3));
        var retrying = (int)Math.Round(v.GetValueOrDefault("layers", 3));
        // Calls arriving at each layer: the gateway gets 1; a layer that retries multiplies what it passes down.
        var calls = new long[4];
        calls[0] = 1;
        for (var i = 1; i < 4; i++)
        {
            calls[i] = calls[i - 1] * (i <= retrying ? attempts : 1);
        }

        // Big tokens while they fit; small ones (and at most 80 drawn) for large numbers.
        var big = calls[3] <= 40;
        var cell = big ? 40 : 26;
        const int MaxShown = 80;
        string[] names = ["Gateway", "Orders", "Stock", "Database"];
        string[] subs = ["receives 1 request", "service", "service", "down: every call fails"];
        string[] tones = ["blue", "violet", "violet", "red"];

        var spec = new SimSpec();
        for (var i = 0; i < 4; i++)
        {
            spec.Zones.Add(new SimZone
            {
                Id = $"z{i}", Label = names[i], Sub = subs[i], Tone = tones[i], CellW = cell, CellH = cell,
                X = 20 + i * 250, Y = 70, W = 210, H = 500,
                TX = 10, TY = 80 + i * 184, TW = 580, TH = 168,
            });
        }
        for (var i = 0; i < 3; i++)
        {
            spec.Links.Add(new SimLink { Id = $"l{i}", From = $"z{i}", To = $"z{i + 1}", Tone = i == 2 ? "red" : "slate", Label = i < retrying ? $"×{attempts}" : "×1" });
        }

        spec.Counters.Add(new SimCounter { Id = "db", Label = "Calls reaching the database", Value = "0" });
        spec.Counters.Add(new SimCounter { Id = "factor", Label = "Load multiplier", Value = "×1" });

        var keys = new List<SimKey>
        {
            new()
            {
                Caption = "One user request reaches the gateway. The database behind the services is down.",
                Ms = 1600,
            },
        };
        for (var layer = 0; layer < 4; layer++)
        {
            var shown = (int)Math.Min(calls[layer], MaxShown);
            var key = new SimKey { Ms = layer == 0 ? 1200 : 1700 };
            for (var t = 0; t < shown; t++)
            {
                var id = $"c{layer}-{t}";
                spec.Actors.Add(new SimActor { Id = id, Kind = "token", Tone = tones[layer] });
                key.Set[id] = new SimState { In = $"z{layer}", Slot = t, State = layer == 3 ? "failed" : "live" };
            }
            if (layer > 0) { key.Flow.Add($"l{layer - 1}"); }
            key.Focus.Add($"z{layer}");
            var more = calls[layer] > MaxShown ? $" ({MaxShown} drawn)" : "";
            key.Caption = layer switch
            {
                0 => "The gateway forwards it to Orders.",
                3 => $"The database receives {Fmt(calls[3])} calls{more}, and every one fails.",
                _ => $"{names[layer]} receives {Fmt(calls[layer])} call{(calls[layer] == 1 ? "" : "s")}{more}: {names[layer - 1]} {(layer <= retrying ? $"tried each call {attempts} times" : "did not retry")}.",
            };
            if (layer == 3)
            {
                key.Counters["db"] = Fmt(calls[3]);
                key.Counters["factor"] = "×" + Fmt(calls[3]);
                key.Tones["db"] = calls[3] > attempts ? "risk" : "ok";
            }
            keys.Add(key);
        }
        keys.Add(new SimKey
        {
            Caption = retrying <= 1
                ? $"Retrying in one layer keeps it to {Fmt(calls[3])} call{(calls[3] == 1 ? "" : "s")}: the load stays proportional."
                : $"One request became {Fmt(calls[3])} database calls: {attempts} attempts in {retrying} layers is {attempts}^{retrying}. Retry in one layer only.",
            Ms = 2600,
        });
        keys[0].Set["c0-0"] = new SimState { In = "z0", Slot = 0 };
        spec.Keys = keys;
        return spec;
    }

    private static string Fmt(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
}
