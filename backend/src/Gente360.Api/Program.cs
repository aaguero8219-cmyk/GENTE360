using Gente360.Api.Endpoints;
using Gente360.Api.Middleware;
using Gente360.Dominio.Institucion;
using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Contexto de institucion y su interceptor viven POR PETICION (scoped): jamas singleton,
// para no congelar ni filtrar el tenant entre peticiones.
builder.Services.AddScoped<ContextoInstitucionPeticion>();
builder.Services.AddScoped<IContextoInstitucion>(sp => sp.GetRequiredService<ContextoInstitucionPeticion>());
builder.Services.AddScoped<InstitucionConnectionInterceptor>();
builder.Services.AddDbContext<Gente360DbContext>((sp, opciones) =>
    opciones.UseNpgsql(builder.Configuration.GetConnectionString("Gente360"))
        .AddInterceptors(sp.GetRequiredService<InstitucionConnectionInterceptor>()));
builder.Services.AddScoped<IInstitucionRepositorio, InstitucionRepositorio>();

// El esquema de autenticacion (JWT) se cablea en T5; aqui solo la politica de plataforma.
builder.Services.AddAuthentication();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(InstitucionesEndpoints.PoliticaAdminPlataforma, p => p
        .RequireAuthenticatedUser()
        .RequireRole(InstitucionesEndpoints.RolAdminPlataforma)
        // Admin de plataforma = sin institucion_id.
        .RequireAssertion(ctx => ctx.User.FindFirst(ResolucionInstitucionMiddleware.Claim) is null));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseMiddleware<ResolucionInstitucionMiddleware>();
app.UseAuthorization();

app.MapGet("/salud", () => Results.Ok(new { estado = "ok" }));
app.MapInstituciones();

app.Run();

public partial class Program;
