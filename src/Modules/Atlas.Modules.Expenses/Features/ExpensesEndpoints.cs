using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.SharedKernel.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Expenses.Features;

internal static class ExpensesEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var mine = api.MapGroup("").WithTags("Expenses").RequireAuthorization();
        mine.MapGet("/expenses", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListLedgersQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Your trips with what was spent, the budget and where you stand.");
        mine.MapGet("/exchange-rates", async (string from, string to, DateOnly on, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetRateQuery(from, to, on), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("The ECB reference rate on a day, or the last one before it. The rate is null when there is none.");

        var trip = api.MapGroup("/trips/{id:guid}").WithTags("Expenses").RequireAuthorization();
        trip.AddEndpointFilter<LedgerChangeFilter>();
        trip.MapGet("/expenses", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetLedgerQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Everything about the trip's money: expenses, payments, budget, balances and the fewest payments that settle them.");
        trip.MapPost("/expenses", async (Guid id, SaveExpenseRequest body, [FromHeader(Name = "Idempotency-Key")] Guid? key, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SaveExpenseCommand(user.GetUserId(), id, null, body, key), ct).ConfigureAwait(false)).ToHttpResult(e => TypedResults.Created($"/api/v1/trips/{id}/expenses", e)))
            .WithSummary("Adds an expense. Send an Idempotency-Key (a UUID) so that a repeated request adds it once.");
        trip.MapPut("/expenses/{expenseId:guid}", async (Guid id, Guid expenseId, SaveExpenseRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveExpenseCommand(user.GetUserId(), id, expenseId, body, null), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        trip.MapDelete("/expenses/{expenseId:guid}", async (Guid id, Guid expenseId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeleteExpenseCommand(user.GetUserId(), id, expenseId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        trip.MapGet("/expenses/export.csv", async (Guid id, HttpContext http, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ExportLedgerQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(file =>
                {
                    http.Response.Headers.CacheControl = "private, no-store";
                    http.Response.Headers.XContentTypeOptions = "nosniff";
                    return TypedResults.File(file, "text/csv; charset=utf-8", "atlas-expenses.csv");
                }))
            .WithSummary("Downloads the expenses and payments as a spreadsheet file.");
        trip.MapPut("/budget", async (Guid id, SaveBudgetRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SaveBudgetCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Sets the budget and the limits by category. Send the version you read.");
        trip.MapPost("/settlements", async (Guid id, SaveSettlementRequest body, [FromHeader(Name = "Idempotency-Key")] Guid? key, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new AddSettlementCommand(user.GetUserId(), id, body, key), ct).ConfigureAwait(false)).ToHttpResult(s => TypedResults.Created($"/api/v1/trips/{id}/expenses", s)))
            .WithSummary("Records a payment two people made outside Atlas. Atlas moves no money.");
        trip.MapDelete("/settlements/{settlementId:guid}", async (Guid id, Guid settlementId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeleteSettlementCommand(user.GetUserId(), id, settlementId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
    }
}
