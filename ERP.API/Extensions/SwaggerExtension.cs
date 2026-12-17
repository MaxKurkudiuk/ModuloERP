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
            // Stage 27: surface the XML doc comments of the controllers as
            // endpoint descriptions in the Swagger UI.
            options.IncludeXmlComments(
                Path.Combine(AppContext.BaseDirectory, "ERP.API.xml"),
                includeControllerXmlComments: true);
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
