using System.Globalization;
Console.WriteLine($"portal, module {typeof(Invoice).Module.ModuleVersionId}");   // the first line of the log
try { Invoice.Print(new Order("4711", [new("K-100", "2", "12.40"), new("K-200", "1 pc", "3.10")])); }
catch (Exception e) { Console.WriteLine(e); }

record Line(string Article, string Pieces, string Price);
record Order(string Number, List<Line> Lines);

static class Invoice
{
    public static void Print(Order order)
    {
        // the customer wants the date in front of it
        Console.WriteLine($"{DateTime.Today:yyyy-MM-dd} invoice for {order.Number}");
        var total = Total(order);
        Console.WriteLine(total);
    }

    static decimal Total(Order order)
    {
        decimal sum = 0;
        if (order.Lines.Count == 0) { throw new InvalidOperationException("An order without lines"); }
        foreach (var line in order.Lines) { sum += int.Parse(line.Pieces, CultureInfo.InvariantCulture) * decimal.Parse(line.Price, CultureInfo.InvariantCulture); }
        return sum;
    }
}
