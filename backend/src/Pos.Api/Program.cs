using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Pos.Api.ErrorHandling;
using Pos.Api.Security;
using Pos.Api.Versioning;
using Pos.Application.Auth;
using Pos.Application;
using Pos.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// La API key de Odoo vive en user-secrets (Development) o en la variable Odoo__ApiKey; nunca en el repositorio.
Console.WriteLine($"Entorno: {builder.Environment.EnvironmentName} | Odoo:ApiKey configurada: {!string.IsNullOrWhiteSpace(builder.Configuration["Odoo:ApiKey"])}");

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Autenticación del operador: JWT firmado con una clave que solo existe en user-secrets / variables de entorno.
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ClockSkew = TimeSpan.FromMinutes(1),
            RoleClaimType = System.Security.Claims.ClaimTypes.Role,
        };
    });

// Autorización basada en políticas — las reglas están centralizadas aquí, no en los controladores.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(OperatorRoles.Admin, policy =>
        policy.RequireAuthenticatedUser().RequireRole(OperatorRoles.Admin));
    options.AddPolicy(OperatorRoles.Cashier, policy =>
        policy.RequireAuthenticatedUser().RequireRole(OperatorRoles.Admin, OperatorRoles.Cashier));
});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

if (builder.Environment.IsDevelopment())
{
    // Documentación Swagger / OpenAPI con soporte para autenticación Bearer JWT y esquemas XML
    builder.Services.AddSwaggerGen(c =>
    {
        c.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "POS Odoo Community API",
            Version = "v1",
            Description = "API REST del sistema Punto de Venta (POS) integrado con Odoo 20 Community vía Clean Architecture (.NET 10). " +
                          "Incluye autenticación JWT con roles (Admin/Cashier), políticas dinámicas, cotización fiscal de compras, " +
                          "cobro en efectivo exacto, idempotencia durable, historial paginado (keyset) y reportes consolidados.",
            Contact = new OpenApiContact
            {
                Name = "Equipo Patrones de Software",
                Url = new Uri("http://localhost:5173")
            }
        });

        // Definición de esquema de seguridad Bearer JWT (OpenAPI 3.0 Http Bearer)
        c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Description = "Ingrese el token JWT obtenido en /api/auth/login para autorizar las peticiones.",
            Name = "Authorization",
            In = ParameterLocation.Header,
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT"
        });

        c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            {
                new OpenApiSecuritySchemeReference("Bearer", document, null),
                new List<string>()
            }
        });

        // Incorporación de comentarios XML para documentación de endpoints y modelos
        var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
        var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
        if (File.Exists(xmlPath))
        {
            c.IncludeXmlComments(xmlPath);
        }
    });
}

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<PosExceptionHandler>();

const string FrontendCors = "frontend";
builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>().Configure<IConfiguration>((options, config) =>
{
    var configuredOrigins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
    var envOrigins = (config["CORS_ALLOWED_ORIGINS"] ?? "")
        .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var allowedOrigins = configuredOrigins.Concat(envOrigins)
        .Select(value => value.Trim())
        .Where(value => !value.Contains('*') && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0 &&
            uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0)
        .Select(value => new Uri(value).GetLeftPart(UriPartial.Authority))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    options.AddPolicy(FrontendCors, policy =>
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

app.UseExceptionHandler();

// Middleware de versionamiento formal de la API (añade headers y valida X-Api-Version)
app.UseMiddleware<ApiVersioningMiddleware>();

if (app.Environment.IsDevelopment())
{
    // Swagger UI y especificación OpenAPI JSON
    app.UseSwagger(c =>
    {
        c.RouteTemplate = "openapi/{documentName}.json";
    });
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/openapi/v1.json", "POS Odoo API v1");
        c.RoutePrefix = "swagger";
        c.DocumentTitle = "POS Odoo API - Swagger UI";
        c.DisplayRequestDuration();
    });
}

app.UseCors(FrontendCors);
app.UseAuthentication();
app.UseAuthorization();

// Todo exige token salvo los endpoints marcados con [AllowAnonymous] (login).
app.MapControllers().RequireAuthorization();

app.Run();

public partial class Program;
