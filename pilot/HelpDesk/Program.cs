using Atya.Admin;
using Atya.Admin.Access;
using Atya.Admin.Audit;
using Atya.Admin.Email;
using Atya.Admin.Settings;
using Atya.Admin.SystemInfo;
using Atya.Admin.Users;
using HelpDesk;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddAtyaAdmin(admin => admin
    .AddModule<SystemInfoModule>()
    .AddModule<UsersModule>()
    .AddModule<AccessModule>()
    .AddModule<SettingsModule>()
    .AddModule<AuditModule>()
    .AddModule<EmailModule>()
    .AddModule<HelpDeskModule>());

WebApplication app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapAtyaAdmin();

await app.RunAtyaAdminAsync();
