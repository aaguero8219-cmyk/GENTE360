using Gente360.Api.Endpoints;
using Gente360.Api.Middleware;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Seguridad;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Contexto de institucion y su interceptor viven POR PETICION (scoped): jamas singleton,
// para no congelar ni filtrar el tenant entre peticiones.
builder.Services.AddScoped<ContextoInstitucionPeticion>();
builder.Services.AddScoped<IContextoInstitucion>(sp => sp.GetRequiredService<ContextoInstitucionPeticion>());
builder.Services.AddScoped<InstitucionConnectionInterceptor>();
// Misma configuracion para el DbContext por peticion y para la fabrica SCOPED (la usa BitacoraServicio):
// ambos resuelven el interceptor y el IContextoInstitucion de la peticion actual (jamas un singleton).
void ConfigurarDb(IServiceProvider sp, DbContextOptionsBuilder opciones) =>
    opciones.UseNpgsql(builder.Configuration.GetConnectionString("Gente360"))
        .AddInterceptors(sp.GetRequiredService<InstitucionConnectionInterceptor>());
builder.Services.AddDbContextFactory<Gente360DbContext>(ConfigurarDb, ServiceLifetime.Scoped);
builder.Services.AddDbContext<Gente360DbContext>(ConfigurarDb);
builder.Services.AddScoped<IInstitucionRepositorio, InstitucionRepositorio>();

// Seguridad: actor, bitacora, autorizacion, SoD y emision de JWT.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IContextoUsuario, ContextoUsuarioHttp>();
builder.Services.AddScoped<IBitacoraServicio, BitacoraServicio>();
builder.Services.AddSingleton<IAutorizacion, AutorizacionServicio>();
builder.Services.AddSingleton<ISegregacionFunciones, SegregacionFunciones>();

// El secreto de firma NUNCA va en el repo: user-secrets (Jwt:Secreto) o variable de entorno Jwt__Secreto.
// Se lee de forma diferida (la ausencia falla cerrada al emitir/validar); en Produccion se exige al arrancar.
var jwtOpciones = builder.Services.AddOptions<JwtOpciones>().Bind(builder.Configuration.GetSection(JwtOpciones.Seccion));
if (builder.Environment.IsProduction())
    jwtOpciones.Validate(o => o.Secreto?.Length >= JwtOpciones.LongitudMinimaSecreto,
        "Jwt:Secreto no configurado o demasiado corto.").ValidateOnStart();
builder.Services.AddScoped<JwtEmisor>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<Microsoft.Extensions.Options.IOptions<JwtOpciones>>((o, jwt) =>
    {
        var j = jwt.Value;
        o.MapInboundClaims = false; // "sub" y "role" se conservan tal cual
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = j.Emisor,
            ValidateAudience = true, ValidAudience = j.Audiencia, // el reto MFA (otra audiencia) no sirve aqui
            ValidateIssuerSigningKey = true, IssuerSigningKey = JwtEmisor.Clave(j),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "sub", RoleClaimType = "role",
        };
    });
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
app.MapAutenticacion();
app.MapInstituciones();

app.Run();

public partial class Program;
