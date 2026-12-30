using System.Globalization;
using System.Text;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Clasificacion;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Clasificacion;

public sealed record ErrorImportacion(int Fila, string Mensaje);

/// <summary>Resultado: filas que crearon algo, filas que solo actualizaron lo existente, filas vacias omitidas y errores por fila.</summary>
public sealed record ResultadoImportacion(int Creados, int Actualizados, int Omitidos, IReadOnlyList<ErrorImportacion> Errores);

/// <summary>
/// Importador de la Relacion de Puestos (CSV). La PRIMERA fila son los encabezados; las columnas se ubican por
/// nombre (sin distinguir mayusculas, tildes ni espacios/guiones; ej. "Codigo Clase" == "codigo_clase"). Todas son
/// opcionales salvo lo que exija cada entidad:
///   Clase:        codigo_clase, nombre_clase (obligatorio si la clase es nueva), estrato, regimen (ServicioCivil|Institucional|Otro)
///   Especialidad: codigo_especialidad, nombre_especialidad (obligatorio si es nueva); se liga a la clase de la fila
///   Categoria:    codigo_categoria, nivel_salarial, salario_base
///   Plaza:        numero_plaza, jornada, condicion (Propiedad|Interino|Confianza|PlazoFijo), codigo_unidad,
///                 programa, subprograma, actividad, partida, subpartida, fuente_financiamiento
/// Una fila puede definir catalogos, una plaza, o ambos. Una plaza exige codigo_clase (la clase se resuelve dentro de
/// la institucion; su nombre queda como clase textual de la plaza), jornada y condicion.
/// Idempotencia: clases/especialidades por (institucion, Codigo), categorias por CodigoCategoria, plazas por Numero.
/// Guarda anti-inyeccion: toda celda que empiece por = + - @ (tras recortar), tab o CR se RECHAZA: la fila es un
/// error y no se almacena nada de ella. La validacion es por fila; una fila mala no aborta el lote.
/// </summary>
public sealed class ImportadorRelacionPuestos(Gente360DbContext db, IPlazaRepositorio plazas, Gente360.Dominio.Planillas.Escala.IEscalasAprobadas escalas)
{
    private sealed class Fila(Dictionary<string, string> v)
    {
        public string? Get(string k) => v.TryGetValue(k, out var s) && s.Length > 0 ? s : null;
    }

    private sealed class ErrorFila(string mensaje) : Exception(mensaje);

    public async Task<ResultadoImportacion> ImportarAsync(long inst, long? usuarioId, string csv, DateOnly hoy, CancellationToken ct = default)
    {
        hayEscala = null;
        var filas = LectorCsv.Leer(csv).ToList();
        var errores = new List<ErrorImportacion>();
        if (filas.Count == 0) return new(0, 0, 0, [new(1, "El archivo est\u00e1 vac\u00edo.")]);
        var cab = filas[0].Select(Normalizar).ToArray();

        int creados = 0, actualizados = 0, omitidos = 0;
        for (var i = 1; i < filas.Count; i++)
        {
            var n = i; // fila de datos, 1-based (encabezado excluido)
            var celdas = filas[i];
            if (celdas.All(string.IsNullOrWhiteSpace)) { omitidos++; continue; }
            try
            {
                var valores = new Dictionary<string, string>();
                for (var j = 0; j < cab.Length && j < celdas.Length; j++)
                {
                    var c = celdas[j].Trim();
                    if (c.Length > 0 && "=+-@".Contains(c[0]))
                        throw new ErrorFila($"La columna '{cab[j]}' empieza con un car\u00e1cter de f\u00f3rmula (= + - @) y se rechaz\u00f3.");
                    if (c.Length > 0) valores[cab[j]] = c;
                }
                var creo = await ProcesarAsync(inst, usuarioId, new Fila(valores), hoy, ct);
                if (creo) creados++; else actualizados++;
            }
            catch (ErrorFila ex) { db.ChangeTracker.Clear(); errores.Add(new(n, ex.Message)); }
            catch (DbUpdateException) { db.ChangeTracker.Clear(); errores.Add(new(n, "No se pudo guardar la fila (dato duplicado o referencia inv\u00e1lida).")); }
        }
        return new(creados, actualizados, omitidos, errores);
    }

    private bool? hayEscala; // una consulta por lote de importacion

    private async Task<bool> HayEscalaAsync(long inst, CancellationToken ct) => hayEscala ??= await escalas.HayAlgunaAsync(inst, ct);

    /// <summary>Devuelve true si la fila creo algo nuevo; false si solo actualizo registros existentes.</summary>
    private async Task<bool> ProcesarAsync(long inst, long? usuarioId, Fila f, DateOnly hoy, CancellationToken ct)
    {
        var creo = false;
        var codClase = f.Get("codigo_clase");
        var codEsp = f.Get("codigo_especialidad");
        var codCat = f.Get("codigo_categoria");
        var numero = f.Get("numero_plaza");
        if (codClase is null && codEsp is null && codCat is null && numero is null)
            throw new ErrorFila("La fila no define clase, especialidad, categor\u00eda ni plaza.");
        Largo(codClase, 50, "codigo_clase"); Largo(codEsp, 50, "codigo_especialidad"); Largo(codCat, 50, "codigo_categoria"); Largo(numero, 100, "numero_plaza");

        // Categoria (primero: la clase puede referenciarla).
        CategoriaSalarial? cat = null;
        if (codCat is not null)
        {
            cat = await db.CategoriasSalariales.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.CodigoCategoria == codCat, ct);
            var creoCategoria = cat is null;
            if (cat is null) { cat = new CategoriaSalarial { InstitucionId = inst, CodigoCategoria = codCat, VigenteDesde = hoy }; db.CategoriasSalariales.Add(cat); creo = true; }
            if (f.Get("nivel_salarial") is { } nivel) { Largo(nivel, 50, "nivel_salarial"); cat.NivelSalarial = nivel; }
            if (f.Get("salario_base") is { } sb)
            {
                if (!decimal.TryParse(sb, NumberStyles.Number, CultureInfo.InvariantCulture, out var monto) || monto < 0 || monto > 999999999999.99m)
                    throw new ErrorFila("El salario base no es un monto v\u00e1lido (use punto decimal, sin separador de miles).");
                // Con escala aprobada el monto de una categoria existente lo fija la escala; una nueva si lo recibe.
                if (creoCategoria || !await HayEscalaAsync(inst, ct)) cat.SalarioBase = monto;
            }
        }

        // Clase.
        ClasePuesto? clase = null;
        if (codClase is not null)
        {
            clase = await db.ClasesPuesto.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Codigo == codClase, ct);
            var nombre = f.Get("nombre_clase");
            if (clase is null)
            {
                if (nombre is null) throw new ErrorFila($"La clase '{codClase}' no existe y la fila no trae nombre_clase.");
                clase = new ClasePuesto { InstitucionId = inst, Codigo = codClase, Nombre = nombre, VigenteDesde = hoy };
                db.ClasesPuesto.Add(clase); creo = true;
            }
            if (nombre is not null) { Largo(nombre, 200, "nombre_clase"); clase.Nombre = nombre; }
            if (f.Get("estrato") is { } e) { Largo(e, 50, "estrato"); clase.Estrato = e; }
            if (f.Get("regimen") is { } r)
            {
                if (long.TryParse(r, out _) || !Enum.TryParse<RegimenClasificacion>(r, true, out var reg) || !Enum.IsDefined(reg))
                    throw new ErrorFila("El r\u00e9gimen no es v\u00e1lido (ServicioCivil, Institucional u Otro).");
                clase.Regimen = reg;
            }
        }
        else if (numero is not null && f.Get("codigo_clase") is null)
            throw new ErrorFila("Una plaza requiere codigo_clase.");

        // Guardar catalogos para tener Ids (la especialidad y la plaza los referencian).
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
        if (cat is not null && clase is not null && clase.CategoriaSalarialId is null) { clase.CategoriaSalarialId = cat.Id; await db.SaveChangesAsync(ct); }

        // Especialidad.
        EspecialidadPuesto? esp = null;
        if (codEsp is not null)
        {
            esp = await db.EspecialidadesPuesto.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Codigo == codEsp, ct);
            var nombre = f.Get("nombre_especialidad");
            if (esp is null)
            {
                if (nombre is null) throw new ErrorFila($"La especialidad '{codEsp}' no existe y la fila no trae nombre_especialidad.");
                esp = new EspecialidadPuesto { InstitucionId = inst, Codigo = codEsp, Nombre = nombre, VigenteDesde = hoy };
                db.EspecialidadesPuesto.Add(esp); creo = true;
            }
            if (nombre is not null) { Largo(nombre, 200, "nombre_especialidad"); esp.Nombre = nombre; }
            if (clase is not null) esp.ClaseDePuestoId = clase.Id;
            await db.SaveChangesAsync(ct);
        }

        if (numero is not null) creo |= await ProcesarPlazaAsync(inst, usuarioId, f, numero, clase!, esp, cat, hoy, ct);
        return creo;
    }

    private async Task<bool> ProcesarPlazaAsync(long inst, long? usuarioId, Fila f, string numero, ClasePuesto clase,
        EspecialidadPuesto? esp, CategoriaSalarial? cat, DateOnly hoy, CancellationToken ct)
    {
        var jornada = f.Get("jornada") ?? throw new ErrorFila("La plaza requiere jornada.");
        Largo(jornada, 100, "jornada");
        var condTxt = f.Get("condicion") ?? throw new ErrorFila("La plaza requiere condicion.");
        if (long.TryParse(condTxt, out _) || !Enum.TryParse<Condicion>(condTxt, true, out var condicion) || !Enum.IsDefined(condicion))
            throw new ErrorFila("La condici\u00f3n no es v\u00e1lida (Propiedad, Interino, Confianza o PlazoFijo).");
        long? unidadId = null;
        if (f.Get("codigo_unidad") is { } cu)
        {
            unidadId = await db.Unidades.Where(u => u.InstitucionId == inst && u.Codigo == cu).Select(u => (long?)u.Id).FirstOrDefaultAsync(ct)
                ?? throw new ErrorFila($"La unidad '{cu}' no existe en esta instituci\u00f3n.");
        }
        foreach (var (k, max) in new[] { ("programa", 100), ("subprograma", 100), ("actividad", 100), ("partida", 100), ("subpartida", 100), ("fuente_financiamiento", 100) })
            Largo(f.Get(k), max, k);
        var clasif = new ClasificacionPlaza(clase.Id, esp?.Id, cat?.Id, f.Get("programa"), f.Get("subprograma"), f.Get("actividad"),
            f.Get("subpartida"), f.Get("fuente_financiamiento"));
        var categoriaTxt = cat?.CodigoCategoria;
        var monto = cat?.SalarioBase;
        var partida = f.Get("partida");
        const string just = "Importaci\u00f3n de la Relaci\u00f3n de Puestos";

        var existente = await db.Plazas.AsNoTracking().FirstOrDefaultAsync(p => p.InstitucionId == inst && p.Numero == numero, ct);
        if (existente is null)
        {
            var (res, _) = await plazas.CrearAsync(inst, usuarioId,
                new PlazaAltaDatos(numero, clase.Nombre, jornada, unidadId, condicion, categoriaTxt, monto, partida, just, hoy, clasif), ct);
            if (res != ResultadoPlaza.Ok) throw new ErrorFila(Mensaje(res));
            return true;
        }

        // Existente: solo se registran movimientos si algo cambia (reimportar lo mismo no ensucia el historial).
        var cambioClase = existente.Clase != clase.Nombre || existente.Jornada != jornada || existente.Condicion != condicion
            || existente.ClaseDePuestoId != clase.Id || (esp is not null && existente.EspecialidadId != esp.Id);
        if (cambioClase)
        {
            var res = await plazas.ReclasificarAsync(inst, usuarioId, existente.Id, clase.Nombre, jornada, condicion, just, hoy, clasif, ct);
            if (res != ResultadoPlaza.Ok) throw new ErrorFila(Mensaje(res));
        }
        var cambioPresup = (cat is not null && (existente.CategoriaSalarialId != cat.Id || existente.CategoriaSalarial != categoriaTxt || existente.MontoBase != monto))
            || (partida is not null && existente.Partida != partida)
            || (f.Get("programa") is { } pr && existente.Programa != pr) || (f.Get("subprograma") is { } sp && existente.Subprograma != sp)
            || (f.Get("actividad") is { } ac && existente.Actividad != ac) || (f.Get("subpartida") is { } su && existente.Subpartida != su)
            || (f.Get("fuente_financiamiento") is { } ff && existente.FuenteFinanciamiento != ff);
        if (cambioPresup)
        {
            var res = await plazas.CambiarPresupuestoAsync(inst, usuarioId, existente.Id, categoriaTxt ?? existente.CategoriaSalarial,
                monto ?? existente.MontoBase, partida ?? existente.Partida, just, hoy, clasif, ct);
            if (res != ResultadoPlaza.Ok) throw new ErrorFila(Mensaje(res));
        }
        if (unidadId is not null && existente.UnidadId != unidadId)
        {
            var res = await plazas.TrasladarAsync(inst, usuarioId, existente.Id, unidadId, just, hoy, ct);
            if (res != ResultadoPlaza.Ok) throw new ErrorFila(Mensaje(res));
        }
        return false;
    }

    private static string Mensaje(ResultadoPlaza r) => r switch
    {
        ResultadoPlaza.NumeroDuplicado => "El n\u00famero de plaza ya existe.",
        ResultadoPlaza.UnidadInvalida => "La unidad no es v\u00e1lida para esta instituci\u00f3n.",
        ResultadoPlaza.ClasificacionInvalida => "La clasificaci\u00f3n no es v\u00e1lida para esta instituci\u00f3n.",
        ResultadoPlaza.RequiereVacante => "La plaza est\u00e1 ocupada: no se puede reclasificar durante la importaci\u00f3n.",
        ResultadoPlaza.PlazaEliminada => "La plaza est\u00e1 eliminada.",
        _ => "No se pudo aplicar el cambio a la plaza.",
    };

    private static void Largo(string? v, int max, string campo)
    {
        if (v is not null && v.Length > max) throw new ErrorFila($"La columna '{campo}' excede {max} caracteres.");
    }

    /// <summary>Minusculas, sin tildes, y espacios/guiones convertidos en '_'.</summary>
    private static string Normalizar(string s)
    {
        var d = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch is ' ' or '-' ? '_' : ch);
        }
        return sb.ToString();
    }
}
