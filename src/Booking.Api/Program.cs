var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();
builder.AddObservability();
builder.AddDatabase();
builder.AddEmail();
builder.AddJobs();
builder.AddIdentityAuth();
builder.Services.AddApiKeys();
builder.Services.AddBookings();
builder.AddDemo();

var app = builder.Build();

app.UseDemo();
app.UseApiDefaults();
app.UseClosedRegistration();
app.UseWebApp();
app.MapHealthEndpoints();

var api = app.NewVersionedApi();
var v1 = api.MapVersionedGroup(ApiVersions.V1);
v1.MapPublicBookingEndpoints();
v1.MapOwnerEndpoints();
v1.MapDemoEndpoints(app.Configuration);
v1.MapAuthEndpoints();
v1.MapApiKeyEndpoints();
v1.MapProfileEndpoints();

var admin = v1.MapGroup("/admin").WithTags("Admin");
admin.MapAuditAdminEndpoints();
admin.MapJobAdminEndpoints();
admin.MapUserAdminEndpoints();

app.MapWebAppFallback();

await app.PrepareDatabaseAsync();
await app.RunAsync();
