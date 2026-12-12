using CafeFlow.Web;
using MongoDB.Driver;
using CafeFlow.Application;
using CafeFlow.Domain;
using CafeFlow.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("CafeFlow") ??
    throw new InvalidOperationException("Configure ConnectionStrings:CafeFlow in user secrets or the environment.");
builder.Services.AddDbContext<Store>(options => options.UseSqlServer(connection));
builder.Services.AddScoped<ISales, SalesService>();
builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
{
    options.Password.RequiredLength = 12;
    options.User.RequireUniqueEmail = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
}).AddEntityFrameworkStores<Store>().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Denied";
    options.Cookie.HttpOnly = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnRedirectToLogin = c =>
    {
        if (c.Request.Path.StartsWithSegments("/api")) c.Response.StatusCode = 401;
        else c.Response.Redirect(c.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = c =>
    {
        if (c.Request.Path.StartsWithSegments("/api")) c.Response.StatusCode = 403;
        else c.Response.Redirect(c.RedirectUri);
        return Task.CompletedTask;
    };
});
builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddProblemDetails();
var mongoConnection = builder.Configuration["MongoAudit:ConnectionString"];
if (!string.IsNullOrWhiteSpace(mongoConnection))
{
    var mongoDatabase = builder.Configuration["MongoAudit:Database"] ?? "cafeflow_audit";
    builder.Services.AddSingleton<IMongoCollection<AuditDocument>>(_ =>
    {
        var settings = MongoClientSettings.FromConnectionString(mongoConnection);
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(5);
        return new MongoClient(settings).GetDatabase(mongoDatabase).GetCollection<AuditDocument>("activity");
    });
    builder.Services.AddHostedService<MongoAuditMirror>();
}
var app = builder.Build();
if (args.Contains("--init-db"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var services = scope.ServiceProvider;
    await services.GetRequiredService<Store>().Database.MigrateAsync();
    await EnsureRoles(services);
    var users = services.GetRequiredService<UserManager<IdentityUser>>();
    if (!(await users.GetUsersInRoleAsync(Roles.Admin)).Any())
    {
        var email = builder.Configuration["Bootstrap:Email"] ?? throw new InvalidOperationException("Set Bootstrap:Email.");
        var password = builder.Configuration["Bootstrap:Password"] ?? throw new InvalidOperationException("Set Bootstrap:Password.");
        if (await users.FindByEmailAsync(email) is not null) throw new InvalidOperationException("The bootstrap email already exists. Choose a new email.");
        var user = new IdentityUser { UserName = email, Email = email };
        var db = services.GetRequiredService<Store>();
        await using var tx = await db.Database.BeginTransactionAsync();
        Require(await users.CreateAsync(user, password));
        Require(await users.AddToRoleAsync(user, Roles.Admin));
        await tx.CommitAsync();
    }
    return;
}
await using (var startupScope = app.Services.CreateAsyncScope())
{
    var db = startupScope.ServiceProvider.GetRequiredService<Store>();
    if (await db.Database.CanConnectAsync() && !(await db.Database.GetPendingMigrationsAsync()).Any())
        await EnsureRoles(startupScope.ServiceProvider);
}
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseExceptionHandler("/Home/Error");
if (!string.Equals(builder.Configuration["AllowHttp"], "true", StringComparison.OrdinalIgnoreCase))
    app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.Run();

static async Task EnsureRoles(IServiceProvider services)
{
    var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
    foreach (var role in Roles.All)
        if (!await roles.RoleExistsAsync(role)) Require(await roles.CreateAsync(new IdentityRole(role)));
}
static void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
}
public partial class Program { }
