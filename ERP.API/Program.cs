using ERP.API.Extensions;
using ERP.API.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.ConfigureDbContext();

// Swagger (Swashbuckle) with JWT Bearer support.
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "ModularERP API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the JWT token. Swagger adds the 'Bearer ' prefix automatically.",
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
    });
});

builder.Services.AddControllers();

builder.ConfigureIdentity();

builder.ConfigureInventory();

builder.ConfigureSales();

// CORS for the Angular dev server. Without this, browsers block all
// cross-origin API calls from http://localhost:4200 (different port = different origin).
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseCors("Frontend");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Test-only endpoint to verify role-based access control (Stage 3.7).
app.MapGet("/user-test", [Authorize] () => "Hello, User!")
    .WithName("GetTestUser");
app.MapGet("/admin-only", [Authorize(Roles = "Admin")] () => "Hello, Admin!")
    .WithName("GetAdminOnly");

app.Run();
