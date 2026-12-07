namespace Example;

public sealed record Order(decimal UnitPrice, int Quantity, decimal Discount);

public sealed class Invoice
{
    private readonly Order order;

    public Invoice(Order order)
    {
        this.order = order;
    }

    public decimal Total() => order.UnitPrice * order.Quantity * (1 - order.Discount);
}
