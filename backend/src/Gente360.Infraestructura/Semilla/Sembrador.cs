using System.Security.Cryptography;
using System.Text;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Documentos;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using static Gente360.Infraestructura.Semilla.DatosDemo;

namespace Gente360.Infraestructura.Semilla;

/// <summary>
/// Semilla IDEMPOTENTE para dejar el sistema usable de punta a punta: la institucion
/// IFAM demo y dos usuarios administradores (plataforma e institucion), mas un ambiente demo multiinstitucion
/// (arbol de unidades, personas, nombramientos vigentes y un rol de jefatura NO admin). Se ejecuta con la cadena ADMIN
/// (superusuario, sin RLS). Los catalogos globales NO se siembran aqui: los siembra la migracion (fuente unica). Correrla N veces equivale a correrla una: todo se inserta solo si no existe.
/// Las contrasenas se generan al azar SOLO cuando el usuario se crea y se escriben en un archivo local DEV
/// (nunca en el repo ni en la configuracion); si el usuario ya existe no se toca ni se reescribe nada.
/// </summary>
public static class Sembrador
{
    public const string CodigoInstitucion = "ifam";
    public const string CorreoAdminPlataforma = "admin@gente360.dev";
    public const string CorreoAdminInstitucion = "admin@ifam.dev";
    public const string RolAdminPlataforma = "admin_plataforma";
    public const string RolAdminInstitucion = "admin";

    /// <summary>Devuelve cuantos usuarios se crearon en esta corrida (0 en corridas repetidas).</summary>
    public static async Task<int> EjecutarAsync(string cadenaAdmin, string rutaCredenciales, CancellationToken ct = default,
        string? rutaAlmacen = null)
    {
        var opciones = new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(cadenaAdmin).Options;
        await using var db = new Gente360DbContext(opciones);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var institucionId = await SembrarInstitucion(db, ct);

        var nuevas = new List<(string Rol, string Correo, string Clave)>();
        var rolPlataforma = await AsegurarRol(db, null, RolAdminPlataforma, ct);
        var rolInstitucion = await AsegurarRol(db, institucionId, RolAdminInstitucion, ct);
        await AsegurarAdmin(db, null, CorreoAdminPlataforma, "Administrador de plataforma", rolPlataforma, nuevas, ct, etiqueta: "plataforma");
        await AsegurarAdmin(db, institucionId, CorreoAdminInstitucion, "Administrador IFAM (demo)", rolInstitucion, nuevas, ct);

        await SembrarDemo(db, institucionId, nuevas, rutaAlmacen, ct);

        await tx.CommitAsync(ct);
        if (nuevas.Count > 0) EscribirCredenciales(rutaCredenciales, nuevas);
        return nuevas.Count;
    }

    private static async Task<long> SembrarInstitucion(Gente360DbContext db, CancellationToken ct)
    {
        var inst = await db.Instituciones.FirstOrDefaultAsync(i => i.Codigo == CodigoInstitucion, ct);
        if (inst is not null) return inst.Id;
        inst = new Institucion
        {
            Codigo = CodigoInstitucion,
            Nombre = "Instituto de Fomento y Asesor\u00eda Municipal (demo)",
            Tipo = TipoInstitucion.Publico,
            PaqueteNormativo = "cr-sector-publico",
            TerminologiaJson = "{\"persona\":\"Funcionario\",\"unidad\":\"Departamento\"}",
            MarcaJson = "{\"colorPrimario\":\"#1D2958\",\"colorSecundario\":\"#C9A84C\"}",
            ModulosJson = "[\"expediente\",\"personas\"]",
        };
        db.Instituciones.Add(inst);
        await db.SaveChangesAsync(ct);
        return inst.Id;
    }

    private static async Task<long> AsegurarRol(Gente360DbContext db, long? institucionId, string nombre, CancellationToken ct,
        bool esAdmin = true)
    {
        var rol = await db.Roles.FirstOrDefaultAsync(r => r.InstitucionId == institucionId && r.Nombre == nombre, ct);
        if (rol is null)
        {
            rol = new Rol { InstitucionId = institucionId, Nombre = nombre, EsAdmin = esAdmin };
            db.Roles.Add(rol);
            await db.SaveChangesAsync(ct);
        }
        return rol.Id;
    }

    private static async Task AsegurarAdmin(Gente360DbContext db, long? institucionId, string correo, string nombre,
        long rolId, List<(string Rol, string Correo, string Clave)> nuevas, CancellationToken ct,
        string? etiqueta = null, long? personaId = null)
    {
        if (await db.Usuarios.AnyAsync(u => u.InstitucionId == institucionId && u.Correo == correo, ct)) return;
        var clave = GeneradorClaves.Nueva();
        var u = new Usuario
        {
            InstitucionId = institucionId, Correo = correo, Nombre = nombre,
            ContrasenaHash = HashContrasena.Hash(clave), PersonaId = personaId,
        };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync(ct);
        db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rolId, InstitucionId = institucionId });
        await db.SaveChangesAsync(ct);
        nuevas.Add((etiqueta ?? CodigoInstitucion, u.Correo, clave));
    }

    // ---------------------------------------------------------------- ambiente demo (multiinstitucion) ----------------

    private static async Task SembrarDemo(Gente360DbContext db, long ifamId,
        List<(string Rol, string Correo, string Clave)> nuevas, string? rutaAlmacen, CancellationToken ct)
    {
        // IFAM: arbol de unidades, personas, nombramientos vigentes y jefatura de TI.
        await SembrarTiposUnidad(db, ifamId, ct);
        await SembrarCatalogoGrados(db, ifamId, ct);
        var unidadesIfam = await SembrarUnidades(db, ifamId, UnidadesIfam, ct);
        var personasIfam = await SembrarPersonas(db, ifamId, PersonasIfam, unidadesIfam, ct);
        await SembrarNombramientos(db, ifamId, PersonasIfam, personasIfam, unidadesIfam, ct);

        var jefeId = personasIfam[CedulaJefeTI];
        var ti = await db.Unidades.FirstAsync(u => u.Id == unidadesIfam["TI"], ct);
        if (ti.JefaturaPersonaId != jefeId)
        {
            ti.JefaturaPersonaId = jefeId;
            await db.SaveChangesAsync(ct);
        }

        // Rol NO admin: ve solo su poblacion (unidad + descendientes). NO tiene personas.ver.todas.
        var rolJefatura = await AsegurarRol(db, ifamId, DatosDemo.RolJefatura, ct, esAdmin: false);
        await AsegurarPermisos(db, rolJefatura, ifamId, [("personas", "ver"), ("expediente", "ver")], ct);
        await AsegurarAdmin(db, ifamId, CorreoJefatura, "Jefatura de TI (demo)", rolJefatura, nuevas, ct, etiqueta: DatosDemo.RolJefatura, personaId: jefeId);

        // Segunda institucion: marca, terminologia y modulos propios.
        var colegioId = await SembrarColegio(db, ct);
        var rolAdminColegio = await AsegurarRol(db, colegioId, RolAdminInstitucion, ct);
        await AsegurarAdmin(db, colegioId, CorreoAdminColegio, "Administrador Colegio (demo)", rolAdminColegio,
            nuevas, ct, etiqueta: CodigoColegio);
        var unidadesColegio = await SembrarUnidades(db, colegioId, UnidadesColegio, ct);
        var personasColegio = await SembrarPersonas(db, colegioId, PersonasColegio, unidadesColegio, ct);
        await SembrarNombramientos(db, colegioId, PersonasColegio, personasColegio, unidadesColegio, ct);

        var cat = await LeerCatalogos(db, ct);
        await SembrarAtestados(db, ifamId, personasIfam, GradosIfam, CertificacionesIfam, CapacitacionesIfam, ExperienciasIfam, IdiomasIfam, cat, ct);
        await SembrarAtestados(db, colegioId, personasColegio, GradosColegio, [], [], [], IdiomasColegio, cat, ct);

        var almacen = AlmacenObjetosLocal.EnRuta(rutaAlmacen);
        await SembrarDocumentos(db, ifamId, personasIfam, DocumentosIfam, almacen, ct);
        await SembrarDocumentos(db, colegioId, personasColegio, DocumentosColegio, almacen, ct);
    }

    private sealed record CatalogosIds(long NivelBase, long NivelPosgrado, long InstitucionEducativaId, long? PaisId);

    /// <summary>Lee (sin crear) ids de los catalogos globales sembrados por las migraciones.</summary>
    private static async Task<CatalogosIds> LeerCatalogos(Gente360DbContext db, CancellationToken ct)
    {
        var niveles = await db.NivelesAcademicos.OrderBy(n => n.Orden).Select(n => n.Id).ToListAsync(ct);
        var ie = await db.InstitucionesEducativas.OrderBy(i => i.Id).Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
        if (niveles.Count == 0 || ie is null)
            throw new InvalidOperationException("Catalogos de nivel academico / institucion educativa ausentes (migraciones).");
        var pais = await db.Paises.OrderBy(p => p.Id).Select(p => (long?)p.Id).FirstOrDefaultAsync(ct);
        return new CatalogosIds(niveles[niveles.Count / 2], niveles[^1], ie.Value, pais);
    }

    /// <summary>Atestados nacidos Pendiente. Guarda: un atestado por (persona, tipo, campo clave).</summary>
    private static async Task SembrarAtestados(Gente360DbContext db, long institucionId, Dictionary<string, long> personas,
        GradoDemo[] grados, CertificacionDemo[] certs, CapacitacionDemo[] caps, ExperienciaDemo[] exps, IdiomaDemo[] idiomas,
        CatalogosIds cat, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        foreach (var g in grados)
        {
            var pid = personas[g.Cedula];
            if (await db.GradosAcademicos.AnyAsync(a => a.PersonaId == pid && a.NumeroTituloRegistro == g.Registro, ct)) continue;
            db.GradosAcademicos.Add(new GradoAcademico
            {
                InstitucionId = institucionId, PersonaId = pid, FechaCreacion = ahora,
                NivelAcademicoId = g.Posgrado ? cat.NivelPosgrado : cat.NivelBase,
                InstitucionEducativaId = cat.InstitucionEducativaId, PaisId = cat.PaisId,
                Carrera = g.Carrera, Titulo = g.Titulo, FechaObtencion = new DateOnly(g.Anio, 12, 15), NumeroTituloRegistro = g.Registro,
            });
        }
        foreach (var c in certs)
        {
            var pid = personas[c.Cedula];
            if (await db.Certificaciones.AnyAsync(a => a.PersonaId == pid && a.Nombre == c.Nombre, ct)) continue;
            db.Certificaciones.Add(new Certificacion
            {
                InstitucionId = institucionId, PersonaId = pid, FechaCreacion = ahora, Nombre = c.Nombre, EntidadEmisora = c.Emisora,
                NumeroCertificado = c.Numero, FechaEmision = new DateOnly(c.Anio, 6, 1),
                FechaVencimiento = c.AniosVigencia is { } v ? new DateOnly(c.Anio + v, 6, 1) : null,
            });
        }
        foreach (var c in caps)
        {
            var pid = personas[c.Cedula];
            if (await db.Capacitaciones.AnyAsync(a => a.PersonaId == pid && a.Nombre == c.Nombre, ct)) continue;
            db.Capacitaciones.Add(new Capacitacion
            {
                InstitucionId = institucionId, PersonaId = pid, FechaCreacion = ahora, Nombre = c.Nombre, EntidadOrganizadora = c.Entidad,
                Modalidad = c.Modalidad, Horas = c.Horas, FechaInicio = new DateOnly(c.Anio, 3, 10), FechaFin = new DateOnly(c.Anio, 3, 14),
                AreaTematica = c.Area, Financiamiento = c.Institucional ? Gente360.Dominio.Carrera.OrigenFinanciamiento.InstitucionPublica : Gente360.Dominio.Carrera.OrigenFinanciamiento.SinDeclarar,
            });
        }
        foreach (var e in exps)
        {
            var pid = personas[e.Cedula];
            if (await db.ExperienciasLaborales.AnyAsync(a => a.PersonaId == pid && a.Empleador == e.Empleador && a.Puesto == e.Puesto, ct)) continue;
            db.ExperienciasLaborales.Add(new ExperienciaLaboral
            {
                InstitucionId = institucionId, PersonaId = pid, FechaCreacion = ahora, Empleador = e.Empleador, Interna = e.Interna,
                SectorPublico = e.SectorPublico, Puesto = e.Puesto, Tipo = e.Tipo, FechaInicio = new DateOnly(e.AnioInicio, 2, 1),
                FechaFin = e.AnioFin is { } f ? new DateOnly(f, 11, 30) : null, Descripcion = e.Descripcion,
            });
        }
        foreach (var i in idiomas)
        {
            var pid = personas[i.Cedula];
            if (await db.Idiomas.AnyAsync(a => a.PersonaId == pid && a.Nombre == i.Nombre, ct)) continue;
            db.Idiomas.Add(new Idioma
            {
                InstitucionId = institucionId, PersonaId = pid, FechaCreacion = ahora, Nombre = i.Nombre, Nivel = i.Nivel,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>1 tipo documental por institucion + documentos dummy. Guarda: (persona, huella); el objeto solo se escribe si el documento es nuevo.</summary>
    private static async Task SembrarDocumentos(Gente360DbContext db, long institucionId, Dictionary<string, long> personas,
        DocumentoDemo[] datos, AlmacenObjetosLocal almacen, CancellationToken ct)
    {
        var tipo = await db.TiposDocumentales.FirstOrDefaultAsync(t => t.InstitucionId == institucionId && t.Codigo == CodigoTipoDocumental, ct);
        if (tipo is null)
        {
            tipo = new TipoDocumental { InstitucionId = institucionId, Codigo = CodigoTipoDocumental, Nombre = "Constancia (demo)" };
            db.TiposDocumentales.Add(tipo);
            await db.SaveChangesAsync(ct);
        }
        // Tipos documentales en que se archiva el PDF firmado por RUBRICA (Inc 14), idempotente por institucion.
        await Firma.TiposDocumentalesFirma.SembrarAsync(db, institucionId, ct);
        await Expediente.TiposDocumentalesPersona.AsegurarAsync(db, institucionId, ct);
        foreach (var d in datos)
        {
            var pid = personas[d.Cedula];
            var bytes = Encoding.UTF8.GetBytes(d.Contenido);
            string huella;
            await using (var h = new MemoryStream(bytes)) huella = await CalculadoraHuella.Sha256Async(h, ct);
            if (await db.Documentos.AnyAsync(x => x.PersonaId == pid && x.HuellaSha256 == huella, ct)) continue;
            string referencia;
            await using (var s = new MemoryStream(bytes)) referencia = await almacen.GuardarAsync(s, d.Nombre, ct);
            db.Documentos.Add(new Documento
            {
                InstitucionId = institucionId, PersonaId = pid, TipoDocumentalId = tipo.Id, Nombre = d.Nombre, HuellaSha256 = huella,
                ReferenciaObjeto = referencia, TamanoBytes = bytes.Length, Confidencialidad = NivelConfidencialidad.Normal,
                Fecha = DateTimeOffset.UtcNow,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task<long> SembrarColegio(Gente360DbContext db, CancellationToken ct)
    {
        var inst = await db.Instituciones.FirstOrDefaultAsync(i => i.Codigo == CodigoColegio, ct);
        if (inst is not null) return inst.Id;
        inst = new Institucion
        {
            Codigo = CodigoColegio,
            Nombre = "Colegio T\u00e9cnico Profesional (demo)",
            Tipo = TipoInstitucion.Publico,
            PaqueteNormativo = "cr-educacion",
            TerminologiaJson = "{\"persona\":\"Docente\",\"unidad\":\"Departamento Acad\u00e9mico\"}",
            MarcaJson = "{\"colorPrimario\":\"#0F5132\",\"colorSecundario\":\"#B8860B\"}",
            ModulosJson = "[\"expediente\",\"personas\"]",
        };
        db.Instituciones.Add(inst);
        await db.SaveChangesAsync(ct);
        return inst.Id;
    }

    private static readonly (string Nombre, Gente360.Dominio.ManualPuestos.TipoCategoriaGrado Tipo)[] GradosCatalogoDemo =
    [
        ("Primaria", Gente360.Dominio.ManualPuestos.TipoCategoriaGrado.NoProfesional), ("Secundaria", Gente360.Dominio.ManualPuestos.TipoCategoriaGrado.NoProfesional),
        ("T\u00e9cnico", Gente360.Dominio.ManualPuestos.TipoCategoriaGrado.NoProfesional), ("Bachillerato universitario", Gente360.Dominio.ManualPuestos.TipoCategoriaGrado.Profesional),
        ("Licenciatura", Gente360.Dominio.ManualPuestos.TipoCategoriaGrado.Profesional), ("Maestr\u00eda", Gente360.Dominio.ManualPuestos.TipoCategoriaGrado.Profesional),
    ];

    /// <summary>Catalogo de grados academicos del Manual de Puestos: SOLO demo/QA (en produccion lo define la institucion). Idempotente.</summary>
    private static async Task SembrarCatalogoGrados(Gente360DbContext db, long institucionId, CancellationToken ct)
    {
        var existentes = await db.CatalogoGradosAcademicos.Where(x => x.InstitucionId == institucionId).Select(x => x.Nombre).ToListAsync(ct);
        foreach (var (nombre, tipo) in GradosCatalogoDemo)
        {
            if (existentes.Contains(nombre)) continue;
            db.CatalogoGradosAcademicos.Add(new Gente360.Dominio.ManualPuestos.CatalogoGradoAcademico
            { InstitucionId = institucionId, Nombre = nombre, TipoCategoria = tipo, Activo = true });
        }
        await db.SaveChangesAsync(ct);
    }

    private static readonly (string Codigo, string Nombre, int Nivel)[] TiposUnidadDemo =
    [
        ("JUNTA", "Junta Directiva", 0), ("DIR", "Direcci\u00f3n", 1), ("DEP", "Departamento", 2),
        ("UNI", "Unidad", 3), ("PROC", "Proceso", 4),
    ];

    /// <summary>Tipos de unidad demo del organigrama funcional (Inc 21), idempotente por institucion y codigo.</summary>
    private static async Task SembrarTiposUnidad(Gente360DbContext db, long institucionId, CancellationToken ct)
    {
        var existentes = await db.TiposUnidad.Where(t => t.InstitucionId == institucionId).Select(t => t.Codigo).ToListAsync(ct);
        foreach (var (codigo, nombre, nivel) in TiposUnidadDemo)
        {
            if (existentes.Contains(codigo)) continue;
            db.TiposUnidad.Add(new Gente360.Dominio.Organigrama.TipoUnidad
            { InstitucionId = institucionId, Codigo = codigo, Nombre = nombre, NivelDefault = nivel, Orden = nivel, Activo = true });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Crea las unidades que falten (padres primero) y devuelve codigo -> id.</summary>
    private static async Task<Dictionary<string, long>> SembrarUnidades(Gente360DbContext db, long institucionId,
        UnidadDemo[] datos, CancellationToken ct)
    {
        var ids = await db.Unidades.Where(u => u.InstitucionId == institucionId).ToDictionaryAsync(u => u.Codigo, u => u.Id, ct);
        foreach (var d in datos)
        {
            if (ids.ContainsKey(d.Codigo)) continue;
            var u = new Unidad
            {
                InstitucionId = institucionId, Codigo = d.Codigo, Nombre = d.Nombre,
                PadreId = d.PadreCodigo is null ? null : ids[d.PadreCodigo],
            };
            db.Unidades.Add(u);
            await db.SaveChangesAsync(ct);
            ids[d.Codigo] = u.Id;
        }
        return ids;
    }

    /// <summary>Crea las personas que falten y devuelve cedula -> id.</summary>
    private static async Task<Dictionary<string, long>> SembrarPersonas(Gente360DbContext db, long institucionId,
        PersonaDemo[] datos, Dictionary<string, long> unidades, CancellationToken ct)
    {
        var ids = await db.Personas
            .Where(p => p.InstitucionId == institucionId && p.TipoIdentificacion == TipoIdentificacion.Cedula)
            .ToDictionaryAsync(p => p.NumeroIdentificacion, p => p.Id, ct);
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var d in datos)
        {
            if (ids.ContainsKey(d.Cedula)) continue;
            var ingreso = hoy.AddYears(-d.AnosAtras).AddDays(-30);
            var p = new Persona
            {
                InstitucionId = institucionId, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = d.Cedula,
                Nombre = d.Nombre, PrimerApellido = d.Apellido1, SegundoApellido = d.Apellido2,
                UnidadId = unidades[d.UnidadCodigo], Estado = EstadoPersona.Activo,
                FechaIngreso = ingreso, FechaBaseAntiguedad = ingreso, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync(ct);
            ids[d.Cedula] = p.Id;
        }
        return ids;
    }

    /// <summary>
    /// Un nombramiento vigente abierto por persona activa (la restriccion EXCLUDE impide solapes). Cada alta
    /// ocupa una plaza presupuestada que calza en Unidad/Clase/Jornada (Inc 11): se provisiona una plaza Activa
    /// por persona y se enlaza con el nombramiento.
    /// </summary>
    private static async Task SembrarNombramientos(Gente360DbContext db, long institucionId, PersonaDemo[] datos,
        Dictionary<string, long> personas, Dictionary<string, long> unidades, CancellationToken ct)
    {
        var conVigente = (await db.Nombramientos
            .Where(n => n.InstitucionId == institucionId && n.VigenciaHasta == null)
            .Select(n => n.PersonaId).ToListAsync(ct)).ToHashSet();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var d in datos)
        {
            var personaId = personas[d.Cedula];
            if (conVigente.Contains(personaId)) continue;
            var plazaId = await AsegurarPlaza(db, institucionId, "PL-" + d.Cedula, unidades[d.UnidadCodigo], d.Clase, d.Jornada, d.Condicion, ct);
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = institucionId, PersonaId = personaId, Puesto = d.Puesto, Clase = d.Clase,
                UnidadId = unidades[d.UnidadCodigo], Jornada = d.Jornada, Condicion = d.Condicion, PlazaId = plazaId,
                VigenciaDesde = hoy.AddYears(-d.AnosAtras), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Crea (si falta) una plaza Activa que calza con el nombramiento y devuelve su id. Idempotente por (institucion, numero).</summary>
    private static async Task<long> AsegurarPlaza(Gente360DbContext db, long institucionId, string numero,
        long? unidadId, string clase, string jornada, Condicion condicion, CancellationToken ct)
    {
        var existente = await db.Plazas.FirstOrDefaultAsync(p => p.InstitucionId == institucionId && p.Numero == numero, ct);
        if (existente is not null) return existente.Id;
        var plaza = new Plaza
        {
            InstitucionId = institucionId, Numero = numero, Clase = clase, Jornada = jornada, UnidadId = unidadId,
            Condicion = condicion, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(plaza);
        await db.SaveChangesAsync(ct);
        return plaza.Id;
    }

    private static async Task AsegurarPermisos(Gente360DbContext db, long rolId, long institucionId,
        (string Recurso, string Accion)[] claves, CancellationToken ct)
    {
        foreach (var (recurso, accion) in claves)
        {
            var permisoId = await db.Permisos.Where(p => p.Recurso == recurso && p.Accion == accion)
                .Select(p => (long?)p.Id).FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException($"Permiso {recurso}.{accion} ausente del catalogo (migraciones).");
            if (await db.RolPermisos.AnyAsync(rp => rp.RolId == rolId && rp.PermisoId == permisoId, ct)) continue;
            db.RolPermisos.Add(new RolPermiso { RolId = rolId, PermisoId = permisoId, InstitucionId = institucionId });
        }
        await db.SaveChangesAsync(ct);
    }

    private static void EscribirCredenciales(string ruta, List<(string Rol, string Correo, string Clave)> nuevas)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ruta))!);
        var sb = new StringBuilder();
        if (!File.Exists(ruta))
        {
            sb.AppendLine("# SOLO DEV - credenciales de siembra de Gente 360. NO usar en QA/produccion. NO commitear.");
            sb.AppendLine("# Cambie estas contrasenas en cuanto se despliegue a un ambiente compartido.");
        }
        foreach (var (rol, correo, clave) in nuevas)
            sb.AppendLine($"{rol}\t{correo}\t{clave}");
        File.AppendAllText(ruta, sb.ToString());
    }
}
