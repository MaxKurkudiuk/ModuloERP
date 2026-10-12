using Microsoft.OpenApi;

namespace ERP.API.Extensions;

public static class SwaggerExtension
{
    public static void ConfigureSwagger(this WebApplicationBuilder builder)
    {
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
    }
}
