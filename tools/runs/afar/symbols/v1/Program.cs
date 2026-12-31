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
        Console.WriteLine($"Invoice for {order.Number}");
        var total = Total(order);
        Console.WriteLine(total);
    }

    static decimal Total(Order order)
    {
        decimal sum = 0;
        foreach (var line in order.Lines) { sum += int.Parse(line.Pieces, CultureInfo.InvariantCulture) * decimal.Parse(line.Price, CultureInfo.InvariantCulture); }
        return sum;
    }
}
