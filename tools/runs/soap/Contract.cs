using System.Runtime.Serialization;

/// <summary>What the order system of 2009 offers. The names and the namespace are part of the contract: one wrong letter, and nothing arrives.</summary>
static class Ns { public const string Orders = "http://erp.example/orders/2009"; }

[DataContract(Namespace = Ns.Orders)]
public class Order
{
    [DataMember] public int CustomerNo { get; set; }
    [DataMember] public DateTime DeliveryDate { get; set; }
    [DataMember] public List<OrderLine> Lines { get; set; } = [];
    [DataMember] public string? Reference { get; set; }
}

[DataContract(Namespace = Ns.Orders)]
public class OrderLine
{
    [DataMember] public string? ArticleNo { get; set; }
    [DataMember] public decimal Price { get; set; }
    [DataMember] public int Quantity { get; set; }
}

[DataContract(Namespace = Ns.Orders)]
public class Receipt
{
    [DataMember] public int OrderNo { get; set; }
    [DataMember] public int Pieces { get; set; }
    [DataMember] public decimal Total { get; set; }
}

[DataContract(Namespace = Ns.Orders)]
public class Article
{
    [DataMember] public string? Name { get; set; }
    [DataMember] public string? No { get; set; }
    [DataMember] public decimal Price { get; set; }
}

[DataContract(Namespace = Ns.Orders)]
public class OrderFault
{
    [DataMember] public int Code { get; set; }
    [DataMember] public string? Text { get; set; }
}

/// <summary>The same contract twice: once for the server (CoreWCF), once for the client (System.ServiceModel).</summary>
[CoreWCF.ServiceContract(Namespace = Ns.Orders, Name = "OrderService")]
public interface IOrderService
{
    [CoreWCF.OperationContract, CoreWCF.FaultContract(typeof(OrderFault))] Receipt PlaceOrder(Order order);
    [CoreWCF.OperationContract] List<Article> GetArticles(int from, int count);
    [CoreWCF.OperationContract] DateTime Echo(DateTime when);
}

[System.ServiceModel.ServiceContract(Namespace = Ns.Orders, Name = "OrderService")]
public interface IOrderClient
{
    [System.ServiceModel.OperationContract, System.ServiceModel.FaultContract(typeof(OrderFault))] Task<Receipt> PlaceOrderAsync(Order order);
    [System.ServiceModel.OperationContract] Task<List<Article>> GetArticlesAsync(int from, int count);
    [System.ServiceModel.OperationContract] Task<DateTime> EchoAsync(DateTime when);
}

/// <summary>A stand-in for the old system. It works like the real one, without its forty years of rules.</summary>
public class OldSystem : IOrderService
{
    public static Order? Seen; public static int Calls;
    public Receipt PlaceOrder(Order order)
    {
        Seen = order; Calls++;
        if (order.CustomerNo == 99999) { throw new CoreWCF.FaultException<OrderFault>(new OrderFault { Code = 4711, Text = "customer is blocked" }, new CoreWCF.FaultReason("order refused")); }
        if (order.CustomerNo == 0) { throw new InvalidOperationException("table KUNDEN: row not found"); }
        return new Receipt { OrderNo = 700001, Pieces = order.Lines.Sum(l => l.Quantity), Total = order.Lines.Sum(l => l.Quantity * l.Price) };
    }
    public List<Article> GetArticles(int from, int count) => [.. Enumerable.Range(from, count).Select(i => new Article { No = $"AB-{10000 + i}", Name = $"Spare part {i}", Price = 12.40m })];
    public DateTime Echo(DateTime when) => when;
}
