using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Expenses.Features;
using Atlas.Modules.Expenses.Persistence;
using Atlas.Modules.Expenses.Rates;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Privacy;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Expenses;

/// <summary>Budgets, shared expenses and who owes whom (M8). Atlas keeps the books; it never moves money.</summary>
public static class ExpensesModule
{
    public static IServiceCollection AddExpensesModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<ExpensesDbContext>((sp, o) => o
            .UseExpensesPostgres(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditableInterceptor>()));
        services.AddScoped<LedgerWriter>();
        services.AddScoped<ExpenseNotices>();
        services.AddScoped<RateBook>();
        services.AddHttpClient<EcbRates>(http =>
        {
            http.BaseAddress = EcbRates.Home;
            http.Timeout = TimeSpan.FromSeconds(60);
            http.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        });
        services.AddHostedService<RatesWorker>();
        services.AddScoped<IPersonalDataContributor, ExpensesPersonalData>();
        services.AddScoped<ITripDataOwner, ExpensesTripData>();
        return services;
    }

    public static DbContextOptionsBuilder UseExpensesPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, ExpensesDbContext.Schema, typeof(ExpensesDbContext).Assembly);

    public static RouteGroupBuilder MapExpensesEndpoints(this RouteGroupBuilder api)
    {
        ExpensesEndpoints.Map(api);
        return api;
    }
}
