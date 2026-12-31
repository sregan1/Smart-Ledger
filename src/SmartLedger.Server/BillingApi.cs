using SmartLedger.Data;

namespace SmartLedger.Server;

public static class BillingApi
{
    public static void MapBilling(this RouteGroupBuilder api)
    {
        api.MapGet("/unbilled", (int? customerId, DateOnly? today, BillingService service) => service.UnbilledAsync(customerId, today ?? DateOnly.FromDateTime(DateTime.Today)));
        api.MapPost("/unbilled/draft", (DraftRequest input, BillingService service) => service.DraftAsync(input, DateOnly.FromDateTime(DateTime.Today)));
    }
}
