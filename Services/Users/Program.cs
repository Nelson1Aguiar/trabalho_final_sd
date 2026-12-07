using Observability;
using System.Security.Claims;
using Infrastructure;
using Microsoft.AspNetCore.Identity;
using Users;

var builder = WebApplication.CreateBuilder(args);
builder.AddApplicationLogging();
builder.AddApiServices();
builder.Services.AddSingleton<PasswordHasher<string>>();
builder.Services.AddSingleton<Accounts>();
var app = builder.Build();
app.ObserveRequests();

var accounts = app.MapGroup("/api/users");
accounts.MapPost("/", (Registration request, Accounts service) => service.Register(request, "customer"));
accounts.MapPost("/login", (Credentials request, Accounts service) => service.SignIn(request));
accounts.MapPost("/agents", (Registration request, Accounts service) => service.Register(request, "agent"))
    .RequireAuthorization(Platform.Management);
accounts.MapGet("/me", (ClaimsPrincipal user, Accounts service) => service.GetProfile(user)).RequireAuthorization();
accounts.MapPut("/me", (Profile request, ClaimsPrincipal user, Accounts service) => service.Rename(request, user))
    .RequireAuthorization();
await app.RunObservedAsync(async () =>
{
    await app.InitializeApi();
    await app.Services.GetRequiredService<Accounts>().EnsureManagerAccount();
});
