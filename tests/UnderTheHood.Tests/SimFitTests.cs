using UnderTheHood.Models;
using UnderTheHood.Services;

namespace UnderTheHood.Tests;

public class SimFitTests
{
    // Two zones stacked on a 1000 × 620 canvas, each with one small actor at the top.
    private static SimSpec Stacked() => new()
    {
        Title = "t",
        Zones =
        [
            new SimZone { Id = "a", Label = "A", X = 20, Y = 70, W = 900, H = 240, CellW = 100, CellH = 50 },
            new SimZone { Id = "b", Label = "B", X = 20, Y = 330, W = 900, H = 240, CellW = 100, CellH = 50 },
        ],
        Actors = [new SimActor { Id = "x", Kind = "object", Label = "X" }, new SimActor { Id = "y", Kind = "object", Label = "Y" }],
        Keys =
        [
            new SimKey { Caption = "one", Set = { ["x"] = new SimState { In = "a", Slot = 0 }, ["y"] = new SimState { In = "b", Slot = 0 } } },
            new SimKey { Caption = "two" },
        ],
    };

    [Fact]
    public void Cuts_the_bands_nothing_ever_uses()
    {
        var spec = Stacked();
        var fit = SimFit.For(spec, false);
        Assert.InRange(fit.Height, SimFit.MinWide, 330); // from 620
        var (a, b) = (fit.Map(SimEngine.ZoneRect(spec.Zones[0], false)), fit.Map(SimEngine.ZoneRect(spec.Zones[1], false)));
        Assert.True(a.H < 160 && b.H < 160);
        Assert.Equal(20, b.Y - (a.Y + a.H), 1); // the gap between zones stays
    }

    [Fact]
    public void A_band_used_in_any_keyframe_is_kept()
    {
        var spec = Stacked();
        var before = SimFit.For(spec, false).Height;
        spec.Keys[1].Set["x"] = new SimState { In = "a", Slot = 27 }; // the fourth row of zone a
        Assert.True(SimFit.For(spec, false).Height > before + 40);
    }

    [Fact]
    public void Mapping_keeps_the_order_of_points()
    {
        var fit = SimFit.For(Stacked(), false);
        var ys = Enumerable.Range(0, 63).Select(i => fit.Y(i * 10)).ToList();
        Assert.Equal(ys.Order(), ys);
        Assert.Equal(fit.Height, fit.Y(620), 3);
    }

    [Fact]
    public void An_empty_simulation_keeps_its_canvas() => Assert.Equal(SimEngine.WideH, SimFit.For(new SimSpec(), false).Height);

    [Fact]
    public void Text_shrinks_to_fit_but_stays_readable()
    {
        Assert.Equal(15, SimText.Fit("ok", 200, 15, 9));
        Assert.Equal(9, SimText.Fit(new string('m', 80), 100, 15, 9));
        Assert.InRange(SimText.Fit("Clustered index", 90, 15, 9), 9.5, 14);
    }

    [Fact]
    public void Lead_moves_the_first_slot_down()
    {
        var z = new SimZone { X = 0, Y = 0, W = 300, H = 300, CellW = 100, CellH = 50 };
        Assert.Equal(SimEngine.SlotRect(z, 0, false).Y + 40, SimEngine.SlotRect(z with { Lead = 40 }, 0, false).Y);
    }

    [Fact]
    public void Tall_cells_can_differ_from_wide_ones()
    {
        var z = new SimZone { X = 0, Y = 0, W = 900, H = 300, TX = 0, TY = 0, TW = 300, TH = 300, CellW = 200, CellH = 50, TCellW = 100 };
        Assert.Equal(200, SimEngine.SlotRect(z, 0, false).W);
        Assert.Equal(100, SimEngine.SlotRect(z, 0, true).W);
    }

    [Fact]
    public void A_slot_is_never_wider_than_its_zone()
    {
        var z = new SimZone { X = 0, Y = 0, W = 900, H = 300, TX = 0, TY = 0, TW = 200, TH = 120, CellW = 300, CellH = 200 };
        var slot = SimEngine.SlotRect(z, 0, true);
        Assert.True(slot.W <= 200 && slot.Y + slot.H <= 120);
    }

    [Fact]
    public void Actors_that_overflow_their_zone_or_share_a_slot_are_reported()
    {
        var spec = Stacked();
        spec.Keys[1].Set["x"] = new SimState { In = "a", Slot = 40 }; // past the last row
        spec.Keys[1].Set["y"] = new SimState { In = "b", Slot = 0 };
        Assert.Contains(SimEngine.Validate(spec), e => e.Contains("actor 'x' spills out of zone 'a'"));

        spec.Keys[1].Set["x"] = new SimState { In = "b", Slot = 0 };
        Assert.Contains(SimEngine.Validate(spec), e => e.Contains("sits on top of another one in zone 'b'"));
    }

    [Fact]
    public void Stacked_zones_joined_by_an_arrow_get_room_for_it()
    {
        var spec = Stacked();
        double Gap()
        {
            var fit = SimFit.For(spec, false);
            var (a, b) = (fit.Map(SimEngine.ZoneRect(spec.Zones[0], false)), fit.Map(SimEngine.ZoneRect(spec.Zones[1], false)));
            return b.Y - (a.Y + a.H);
        }
        Assert.Equal(20, Gap(), 1);
        spec.Links.Add(new SimLink { Id = "l", From = "a", To = "b" });
        Assert.Equal(SimFit.LinkGap, Gap(), 1);
    }

    [Fact]
    public void Unknown_icons_are_reported()
    {
        var spec = Stacked();
        spec.Zones[0].Icon = "unicorn";
        spec.Actors[0].Icon = "db";
        Assert.Equal(["zone 'a' has unknown icon 'unicorn'"], SimEngine.Validate(spec));
    }

    [Fact]
    public void Every_icon_is_a_drawable_path() =>
        Assert.All(SimIcons.Names, n => Assert.Matches("^M[-0-9a-zA-Z., ]+$", SimIcons.PathFor(n)));
}
