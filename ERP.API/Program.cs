using ERP.API.Extensions;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

builder.ConfigureDbContext();

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddControllers();

builder.ConfigureIdentity();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Test-only endpoint to verify role-based access control (Stage 3.7).
app.MapGet("/user-test", [Authorize] () => "Hello, User!")
    .WithName("GetTestUser");
app.MapGet("/admin-only", [Authorize(Roles = "Admin")] () => "Hello, Admin!")
    .WithName("GetAdminOnly");

app.Run();
