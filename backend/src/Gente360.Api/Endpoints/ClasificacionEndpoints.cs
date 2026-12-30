using Gente360.Api.Seguridad;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>CRUD de los catalogos de clasificacion de puestos (clases, especialidades, categorias salariales).</summary>
public static class ClasificacionEndpoints
{
    public sealed record ClaseAlta(string? Codigo, string? Nombre, string? Estrato, int? NivelNumerico, string? Subnivel,
        bool? EsClaseAncha, long? ClaseAnchaPadreId, string? Regimen, long? CategoriaSalarialId, string? FuenteNormativa,
        DateOnly? VigenteDesde, DateOnly? VigenteHasta, bool? Activo);
    public sealed record ClaseDto(long Id, string Codigo, string Nombre, string Estrato, int? NivelNumerico, string? Subnivel,
        bool EsClaseAncha, long? ClaseAnchaPadreId, string Regimen, long? CategoriaSalarialId, string? FuenteNormativa,
        DateOnly VigenteDesde, DateOnly? VigenteHasta, bool Activo);

    public sealed record EspecialidadAlta(string? Codigo, string? Nombre, long? ClaseDePuestoId, string? RequisitosAcademicos,
        bool? ColegioProfesionalRequerido, DateOnly? VigenteDesde, DateOnly? VigenteHasta, bool? Activo);
    public sealed record EspecialidadDto(long Id, string Codigo, string Nombre, long? ClaseDePuestoId, string? RequisitosAcademicos,
        bool ColegioProfesionalRequerido, DateOnly VigenteDesde, DateOnly? VigenteHasta, bool Activo);

    public sealed record CategoriaAlta(string? CodigoCategoria, string? NivelSalarial, string? Tipo, decimal? SalarioBase,
        decimal? MontoGlobal, string? ResolucionEscala, DateOnly? VigenteDesde, DateOnly? VigenteHasta, bool? Activo, bool? Profesional = null);
    public sealed record CategoriaDto(long Id, string CodigoCategoria, string? NivelSalarial, string Tipo, decimal? SalarioBase,
        decimal? MontoGlobal, string? ResolucionEscala, DateOnly VigenteDesde, DateOnly? VigenteHasta, bool Activo, bool Profesional);

    public static void MapClasificacion(RouteGroupBuilder g)
    {
        MapClases(g.MapGroup("/clases-puesto"));
        MapEspecialidades(g.MapGroup("/especialidades"));
        MapCategorias(g.MapGroup("/categorias-salariales"));
    }

    private static DateOnly Hoy() => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>Parsea un enum recibido como texto; rechaza valores numericos y no definidos.</summary>
    private static bool TryEnum<T>(string? valor, out T resultado) where T : struct, Enum
    {
        resultado = default;
        if (string.IsNullOrWhiteSpace(valor)) return false;
        var v = valor.Trim();
        if (long.TryParse(v, out _)) return false;
        return Enum.TryParse(v, true, out resultado) && Enum.IsDefined(resultado);
    }

    private static string? ValidarTexto(string? valor, int max, string campo, string etiqueta) =>
        valor is not null && valor.Trim().Length > max ? $"{etiqueta} excede {max} caracteres ({campo})." : null;

    // ---------------- Clases de puesto ----------------
    private static void MapClases(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.ClasesPuesto.AsNoTracking().OrderBy(x => x.Codigo).ToListAsync(ct)).Select(Dto)));

        g.MapGet("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
            await db.ClasesPuesto.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } x
                ? Results.Ok(Dto(x)) : Results.NotFound());

        g.MapPost("/", async (ClaseAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (CatalogosEndpoints.Validar(a.Codigo, a.Nombre) is { } err) return err;
            var regimen = RegimenClasificacion.ServicioCivil;
            if (a.Regimen is not null && !TryEnum(a.Regimen, out regimen))
                return CatalogosEndpoints.Invalido("regimen", "El r\u00e9gimen no es v\u00e1lido (ServicioCivil, Institucional u Otro).");
            if (await ValidarClase(db, null, a, ct) is { } e2) return e2;
            var x = new ClasePuesto
            {
                InstitucionId = ctx.InstitucionId!.Value, Codigo = a.Codigo!.Trim(), Nombre = a.Nombre!.Trim(),
                Activo = a.Activo ?? true, Regimen = regimen, VigenteDesde = a.VigenteDesde ?? Hoy(),
            };
            Aplicar(x, a);
            db.ClasesPuesto.Add(x);
            var res = await CatalogosEndpoints.Guardar(db, ct, () => Results.Created($"/catalogos/clases-puesto/{x.Id}", Dto(x)));
            if (x.Id > 0) await bitacora.Registrar("clase_puesto_alta", "clase_puesto", x.Id.ToString(), null, ct);
            return res;
        });

        g.MapPut("/{id:long}", async (long id, ClaseAlta a, Gente360DbContext db,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (CatalogosEndpoints.Validar(a.Codigo, a.Nombre) is { } err) return err;
            var x = await db.ClasesPuesto.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            var regimen = x.Regimen;
            if (a.Regimen is not null && !TryEnum(a.Regimen, out regimen))
                return CatalogosEndpoints.Invalido("regimen", "El r\u00e9gimen no es v\u00e1lido (ServicioCivil, Institucional u Otro).");
            if (await ValidarClase(db, id, a, ct) is { } e2) return e2;
            var anterior = $"{x.Codigo}|{x.Nombre}|{x.Activo}";
            x.Codigo = a.Codigo!.Trim(); x.Nombre = a.Nombre!.Trim(); x.Regimen = regimen;
            x.Activo = a.Activo ?? x.Activo; x.VigenteDesde = a.VigenteDesde ?? x.VigenteDesde;
            Aplicar(x, a);
            var res = await CatalogosEndpoints.Guardar(db, ct, () => Results.Ok(Dto(x)));
            if (res is not IStatusCodeHttpResult { StatusCode: >= 400 })
                await bitacora.Registrar("clase_puesto_editada", "clase_puesto", id.ToString(), anterior, ct);
            return res;
        });

        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var x = await db.ClasesPuesto.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            x.Activo = false;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("clase_puesto_desactivada", "clase_puesto", id.ToString(), null, ct);
            return Results.NoContent();
        });
    }

    private static void Aplicar(ClasePuesto x, ClaseAlta a)
    {
        x.Estrato = a.Estrato?.Trim() ?? "";
        x.NivelNumerico = a.NivelNumerico;
        x.Subnivel = a.Subnivel?.Trim();
        x.EsClaseAncha = a.EsClaseAncha ?? false;
        x.ClaseAnchaPadreId = a.ClaseAnchaPadreId;
        x.CategoriaSalarialId = a.CategoriaSalarialId;
        x.FuenteNormativa = a.FuenteNormativa?.Trim();
        x.VigenteHasta = a.VigenteHasta;
    }

    private static async Task<IResult?> ValidarClase(Gente360DbContext db, long? id, ClaseAlta a, CancellationToken ct)
    {
        if (ValidarTexto(a.Estrato, 50, "estrato", "El estrato") is { } m1) return CatalogosEndpoints.Invalido("estrato", m1);
        if (ValidarTexto(a.Subnivel, 50, "subnivel", "El subnivel") is { } m2) return CatalogosEndpoints.Invalido("subnivel", m2);
        if (ValidarTexto(a.FuenteNormativa, 300, "fuenteNormativa", "La fuente normativa") is { } m3)
            return CatalogosEndpoints.Invalido("fuenteNormativa", m3);
        if (ValidarVigencia(a.VigenteDesde, a.VigenteHasta) is { } mv) return mv;
        if (a.CategoriaSalarialId is { } cat && !await db.CategoriasSalariales.AnyAsync(c => c.Id == cat, ct))
            return CatalogosEndpoints.Invalido("categoriaSalarialId", "La categor\u00eda salarial no existe en esta instituci\u00f3n.");
        if (a.ClaseAnchaPadreId is { } padre)
        {
            if (padre == id) return CatalogosEndpoints.Invalido("claseAnchaPadreId", "Una clase no puede ser su propia clase ancha.");
            if (!await db.ClasesPuesto.AnyAsync(c => c.Id == padre, ct))
                return CatalogosEndpoints.Invalido("claseAnchaPadreId", "La clase ancha no existe en esta instituci\u00f3n.");
        }
        return null;
    }

    private static ClaseDto Dto(ClasePuesto x) => new(x.Id, x.Codigo, x.Nombre, x.Estrato, x.NivelNumerico, x.Subnivel,
        x.EsClaseAncha, x.ClaseAnchaPadreId, x.Regimen.ToString(), x.CategoriaSalarialId, x.FuenteNormativa,
        x.VigenteDesde, x.VigenteHasta, x.Activo);

    // ---------------- Especialidades ----------------
    private static void MapEspecialidades(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.EspecialidadesPuesto.AsNoTracking().OrderBy(x => x.Codigo).ToListAsync(ct)).Select(Dto)));

        g.MapGet("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
            await db.EspecialidadesPuesto.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } x
                ? Results.Ok(Dto(x)) : Results.NotFound());

        g.MapPost("/", async (EspecialidadAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (CatalogosEndpoints.Validar(a.Codigo, a.Nombre) is { } err) return err;
            if (await ValidarEspecialidad(db, a, ct) is { } e2) return e2;
            var x = new EspecialidadPuesto
            {
                InstitucionId = ctx.InstitucionId!.Value, Codigo = a.Codigo!.Trim(), Nombre = a.Nombre!.Trim(),
                Activo = a.Activo ?? true, VigenteDesde = a.VigenteDesde ?? Hoy(),
            };
            Aplicar(x, a);
            db.EspecialidadesPuesto.Add(x);
            var res = await CatalogosEndpoints.Guardar(db, ct, () => Results.Created($"/catalogos/especialidades/{x.Id}", Dto(x)));
            if (x.Id > 0) await bitacora.Registrar("especialidad_alta", "especialidad_puesto", x.Id.ToString(), null, ct);
            return res;
        });

        g.MapPut("/{id:long}", async (long id, EspecialidadAlta a, Gente360DbContext db,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (CatalogosEndpoints.Validar(a.Codigo, a.Nombre) is { } err) return err;
            var x = await db.EspecialidadesPuesto.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            if (await ValidarEspecialidad(db, a, ct) is { } e2) return e2;
            var anterior = $"{x.Codigo}|{x.Nombre}|{x.Activo}";
            x.Codigo = a.Codigo!.Trim(); x.Nombre = a.Nombre!.Trim();
            x.Activo = a.Activo ?? x.Activo; x.VigenteDesde = a.VigenteDesde ?? x.VigenteDesde;
            Aplicar(x, a);
            var res = await CatalogosEndpoints.Guardar(db, ct, () => Results.Ok(Dto(x)));
            if (res is not IStatusCodeHttpResult { StatusCode: >= 400 })
                await bitacora.Registrar("especialidad_editada", "especialidad_puesto", id.ToString(), anterior, ct);
            return res;
        });

        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var x = await db.EspecialidadesPuesto.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            x.Activo = false;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("especialidad_desactivada", "especialidad_puesto", id.ToString(), null, ct);
            return Results.NoContent();
        });
    }

    private static void Aplicar(EspecialidadPuesto x, EspecialidadAlta a)
    {
        x.ClaseDePuestoId = a.ClaseDePuestoId;
        x.RequisitosAcademicos = a.RequisitosAcademicos?.Trim();
        x.ColegioProfesionalRequerido = a.ColegioProfesionalRequerido ?? false;
        x.VigenteHasta = a.VigenteHasta;
    }

    private static async Task<IResult?> ValidarEspecialidad(Gente360DbContext db, EspecialidadAlta a, CancellationToken ct)
    {
        if (ValidarTexto(a.RequisitosAcademicos, 2000, "requisitosAcademicos", "Los requisitos acad\u00e9micos") is { } m1) return CatalogosEndpoints.Invalido("requisitosAcademicos", m1);
        if (ValidarVigencia(a.VigenteDesde, a.VigenteHasta) is { } mv) return mv;
        if (a.ClaseDePuestoId is { } clase && !await db.ClasesPuesto.AnyAsync(c => c.Id == clase, ct))
            return CatalogosEndpoints.Invalido("claseDePuestoId", "La clase de puesto no existe en esta instituci\u00f3n.");
        return null;
    }

    private static EspecialidadDto Dto(EspecialidadPuesto x) => new(x.Id, x.Codigo, x.Nombre, x.ClaseDePuestoId,
        x.RequisitosAcademicos, x.ColegioProfesionalRequerido, x.VigenteDesde, x.VigenteHasta, x.Activo);

    // ---------------- Categorias salariales ----------------
    private const decimal MontoMaximo = 999999999999.99m;

    private static IResult? ValidarVigencia(DateOnly? desde, DateOnly? hasta) =>
        desde is { } d && hasta is { } h && h < d
            ? CatalogosEndpoints.Invalido("vigenteHasta", "La vigencia final no puede ser anterior a la inicial.")
            : null;

    private static IResult? ValidarMonto(decimal? monto, string campo, string etiqueta) =>
        monto is { } m && (m < 0 || m > MontoMaximo)
            ? CatalogosEndpoints.Invalido(campo, $"{etiqueta} debe estar entre 0 y {MontoMaximo:0.00}.")
            : null;

    private static IResult? ValidarCategoria(CategoriaAlta a)
    {
        if (ValidarCodigoCategoria(a.CodigoCategoria) is { } e1) return e1;
        if (ValidarTexto(a.NivelSalarial, 50, "nivelSalarial", "El nivel salarial") is { } m1) return CatalogosEndpoints.Invalido("nivelSalarial", m1);
        if (ValidarTexto(a.ResolucionEscala, 500, "resolucionEscala", "La resoluci\u00f3n de escala") is { } m2) return CatalogosEndpoints.Invalido("resolucionEscala", m2);
        if (ValidarMonto(a.SalarioBase, "salarioBase", "El salario base") is { } e2) return e2;
        if (ValidarMonto(a.MontoGlobal, "montoGlobal", "El monto global") is { } e3) return e3;
        return ValidarVigencia(a.VigenteDesde, a.VigenteHasta);
    }

    private static IResult? ValidarCodigoCategoria(string? codigo) =>
        string.IsNullOrWhiteSpace(codigo) || codigo.Trim().Length > 50
            ? CatalogosEndpoints.Invalido("codigoCategoria", "El c\u00f3digo de categor\u00eda es obligatorio (m\u00e1ximo 50 caracteres).")
            : null;

    private static void MapCategorias(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.CategoriasSalariales.AsNoTracking().OrderBy(x => x.CodigoCategoria).ToListAsync(ct)).Select(Dto)));

        g.MapGet("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
            await db.CategoriasSalariales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } x
                ? Results.Ok(Dto(x)) : Results.NotFound());

        g.MapPost("/", async (CategoriaAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ValidarCategoria(a) is { } err) return err;
            var tipo = TipoCategoriaSalarial.BaseMasPluses;
            if (a.Tipo is not null && !TryEnum(a.Tipo, out tipo))
                return CatalogosEndpoints.Invalido("tipo", "El tipo no es v\u00e1lido (BaseMasPluses o Global).");
            var x = new CategoriaSalarial
            {
                InstitucionId = ctx.InstitucionId!.Value, CodigoCategoria = a.CodigoCategoria!.Trim(), Tipo = tipo,
                Activo = a.Activo ?? true, VigenteDesde = a.VigenteDesde ?? Hoy(),
            };
            Aplicar(x, a);
            db.CategoriasSalariales.Add(x);
            var res = await CatalogosEndpoints.Guardar(db, ct, () => Results.Created($"/catalogos/categorias-salariales/{x.Id}", Dto(x)));
            if (x.Id > 0) await bitacora.Registrar("categoria_salarial_alta", "categoria_salarial", x.Id.ToString(), null, ct);
            return res;
        });

        g.MapPut("/{id:long}", async (long id, CategoriaAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, Gente360.Dominio.Planillas.Escala.IEscalasAprobadas escalas,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ValidarCategoria(a) is { } err) return err;
            var x = await db.CategoriasSalariales.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            var tipo = x.Tipo;
            if (a.Tipo is not null && !TryEnum(a.Tipo, out tipo))
                return CatalogosEndpoints.Invalido("tipo", "El tipo no es v\u00e1lido (BaseMasPluses o Global).");
            if (await escalas.HayAlgunaAsync(ctx.InstitucionId!.Value, ct)
                && (a.SalarioBase != x.SalarioBase || a.MontoGlobal != x.MontoGlobal))
                return Results.Conflict(new { codigo = "monto_por_escala", mensaje = "Los montos de la categor\u00eda los fija la escala salarial aprobada." });
            var anterior = $"{x.CodigoCategoria}|{x.Tipo}|{x.Activo}";
            x.CodigoCategoria = a.CodigoCategoria!.Trim(); x.Tipo = tipo;
            x.Activo = a.Activo ?? x.Activo; x.VigenteDesde = a.VigenteDesde ?? x.VigenteDesde;
            Aplicar(x, a);
            var res = await CatalogosEndpoints.Guardar(db, ct, () => Results.Ok(Dto(x)));
            if (res is not IStatusCodeHttpResult { StatusCode: >= 400 })
                await bitacora.Registrar("categoria_salarial_editada", "categoria_salarial", id.ToString(), anterior, ct);
            return res;
        });

        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var x = await db.CategoriasSalariales.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            x.Activo = false;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("categoria_salarial_desactivada", "categoria_salarial", id.ToString(), null, ct);
            return Results.NoContent();
        });
    }

    private static void Aplicar(CategoriaSalarial x, CategoriaAlta a)
    {
        x.NivelSalarial = a.NivelSalarial?.Trim();
        x.SalarioBase = a.SalarioBase;
        x.MontoGlobal = a.MontoGlobal;
        x.ResolucionEscala = a.ResolucionEscala?.Trim();
        x.VigenteHasta = a.VigenteHasta;
        if (a.Profesional is { } prof) x.Profesional = prof;
    }

    private static CategoriaDto Dto(CategoriaSalarial x) => new(x.Id, x.CodigoCategoria, x.NivelSalarial, x.Tipo.ToString(),
        x.SalarioBase, x.MontoGlobal, x.ResolucionEscala, x.VigenteDesde, x.VigenteHasta, x.Activo, x.Profesional);
}
