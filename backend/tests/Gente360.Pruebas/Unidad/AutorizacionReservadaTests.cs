using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Seguridad;

namespace Gente360.Pruebas.Unidad;

/// <summary>
/// Recursos reservados (planilla): sin bypass de administracion ni de plataforma. Exigen permiso explicito en un rol
/// de la propia institucion Y una confirmacion de custodia vigente para el mismo recurso.accion.
/// </summary>
public class AutorizacionReservadaTests
{
    private readonly IAutorizacion _auth = new AutorizacionServicio();
    private const long Inst = 10;

    private static Rol RolAdmin() => new() { InstitucionId = Inst, Nombre = "admin", EsAdmin = true };

    private static Rol RolConPermiso(params (string Recurso, string Accion)[] permisos) => new()
    {
        InstitucionId = Inst,
        Nombre = "planillero",
        Permisos = permisos.Select(p => new RolPermiso { Permiso = new Permiso { Recurso = p.Recurso, Accion = p.Accion } }).ToList(),
    };

    private static AccesoReservado Acceso(string accion, EstadoAccesoReservado estado = EstadoAccesoReservado.Confirmado, long inst = Inst) => new()
    {
        InstitucionId = inst,
        UsuarioId = 1,
        Recurso = RecursosReservados.Planilla,
        Accion = accion,
        Estado = estado,
        ConfirmadoPor = 99,
        ConfirmadoEn = DateTimeOffset.UnixEpoch,
    };

    private static Usuario Con(Rol rol, params AccesoReservado[] accesos) => new()
    {
        Id = 1,
        InstitucionId = Inst,
        Roles = [new UsuarioRol { Rol = rol }],
        AccesosReservados = accesos.ToList(),
        CustodiasAcceso = [],
    };

    private static CustodioAcceso Custodia(string recurso = RecursosReservados.Planilla, long inst = Inst, DateTimeOffset? retirado = null) =>
        new() { InstitucionId = inst, UsuarioId = 1, Recurso = recurso, RetiradoEn = retirado };

    [Fact]
    public void Custodia_vigente_del_recurso_no_puede_aunque_tenga_rol_y_confirmacion()
    {
        var u = Con(RolConPermiso(("planilla", "ver")), Acceso("ver"));
        Assert.True(_auth.Puede(u, "planilla", "ver"));

        u.CustodiasAcceso = [Custodia()];
        Assert.False(_auth.Puede(u, "planilla", "ver"));
        Assert.DoesNotContain("planilla.ver", PermisosEfectivos.De(u));

        // Solo cuenta la custodia VIGENTE, del MISMO recurso y de SU institucion.
        u.CustodiasAcceso = [Custodia(retirado: DateTimeOffset.UnixEpoch), Custodia(recurso: "judicial"), Custodia(inst: Inst + 1)];
        Assert.True(_auth.Puede(u, "planilla", "ver"));
        Assert.Contains("planilla.ver", PermisosEfectivos.De(u));
    }

    [Fact]
    public void Planilla_es_reservado_y_personas_no()
    {
        Assert.True(RecursosReservados.Es("planilla"));
        Assert.False(RecursosReservados.Es("personas"));
        Assert.False(RecursosReservados.Es("Planilla")); // ordinal: sin normalizar
    }

    [Fact]
    public void Admin_sin_permiso_ni_confirmacion_no_puede()
        => Assert.False(_auth.Puede(Con(RolAdmin()), "planilla", "ver"));

    [Fact]
    public void Admin_sin_permiso_en_rol_aunque_confirmado_no_puede()
        => Assert.False(_auth.Puede(Con(RolAdmin(), Acceso("ver")), "planilla", "ver"));

    [Fact]
    public void Rol_comun_con_permiso_sin_confirmacion_no_puede()
        => Assert.False(_auth.Puede(Con(RolConPermiso(("planilla", "ver"))), "planilla", "ver"));

    [Fact]
    public void Rol_comun_con_permiso_y_confirmado_puede()
    {
        var u = Con(RolConPermiso(("planilla", "ver")), Acceso("ver"));
        Assert.True(_auth.Puede(u, "planilla", "ver"));
        Assert.True(_auth.Puede(u, "planilla", "ver", institucionId: Inst));
    }

    [Fact]
    public void Rol_comun_con_permiso_y_acceso_suspendido_no_puede()
        => Assert.False(_auth.Puede(Con(RolConPermiso(("planilla", "ver")), Acceso("ver", EstadoAccesoReservado.Suspendido)), "planilla", "ver"));

    [Fact]
    public void Confirmacion_de_otra_accion_no_cubre_ver()
        => Assert.False(_auth.Puede(Con(RolConPermiso(("planilla", "ver"), ("planilla", "calcular")), Acceso("calcular")), "planilla", "ver"));

    [Fact]
    public void Plataforma_no_tiene_bypass_en_reservados()
    {
        var plataforma = new Usuario { Id = 2, InstitucionId = null };
        Assert.False(_auth.Puede(plataforma, "planilla", "ver"));
        Assert.False(_auth.Puede(plataforma, "planilla", "ver", institucionId: Inst));
    }

    [Fact]
    public void Rol_comun_confirmado_no_puede_en_otra_institucion()
    {
        var u = Con(RolConPermiso(("planilla", "ver")), Acceso("ver"));
        Assert.False(_auth.Puede(u, "planilla", "ver", institucionId: 11));
    }

    [Fact]
    public void Confirmacion_registrada_en_otra_institucion_no_cuenta()
        => Assert.False(_auth.Puede(Con(RolConPermiso(("planilla", "ver")), Acceso("ver", inst: 11)), "planilla", "ver"));

    [Fact]
    public void Permiso_en_rol_de_otra_institucion_o_inactivo_no_cuenta()
    {
        var ajeno = RolConPermiso(("planilla", "ver"));
        ajeno.InstitucionId = 11;
        Assert.False(_auth.Puede(Con(ajeno, Acceso("ver")), "planilla", "ver"));

        var inactivo = RolConPermiso(("planilla", "ver"));
        inactivo.Activo = false;
        Assert.False(_auth.Puede(Con(inactivo, Acceso("ver")), "planilla", "ver"));
    }

    [Fact]
    public void Usuario_inactivo_confirmado_no_puede()
    {
        var u = Con(RolConPermiso(("planilla", "ver")), Acceso("ver"));
        u.Activo = false;
        Assert.False(_auth.Puede(u, "planilla", "ver"));
    }

    [Fact]
    public void Admin_conserva_bypass_en_recursos_no_reservados()
    {
        var admin = Con(RolAdmin());
        Assert.True(_auth.Puede(admin, "personas", "ver"));
        Assert.True(_auth.Puede(admin, "expediente", "editar", institucionId: Inst));
        Assert.False(_auth.Puede(admin, "personas", "ver", institucionId: 11));

        var plataforma = new Usuario { Id = 2, InstitucionId = null };
        Assert.True(_auth.Puede(plataforma, "personas", "ver", institucionId: 99));
    }

    [Fact]
    public void Custodias_sin_cargar_niega_reservados_falla_cerrada()
    {
        // Un cargador que olvide IncluirAutorizacion() deja CustodiasAcceso en null: se deniega el reservado en vez de
        // apagar en silencio la regla de que quien custodia no accede. Los recursos no reservados no cambian.
        var u = Con(RolConPermiso(("planilla", "ver"), ("personas", "ver")), Acceso("ver"));
        u.CustodiasAcceso = null;
        Assert.False(_auth.Puede(u, "planilla", "ver"));
        Assert.Equal(["personas.ver"], PermisosEfectivos.De(u));
        Assert.True(_auth.Puede(u, "personas", "ver"));
    }

    [Fact]
    public void PermisosEfectivos_admin_devuelve_asterisco_mas_reservados_confirmados()
    {
        // Admin con planilla.ver en otro rol suyo y confirmado: "*" + planilla.ver. calcular esta confirmado pero sin permiso: no sale.
        var admin = new Usuario
        {
            Id = 1,
            InstitucionId = Inst,
            Roles = [new UsuarioRol { Rol = RolAdmin() }, new UsuarioRol { Rol = RolConPermiso(("planilla", "ver"), ("planilla", "revisar")) }],
            AccesosReservados = [Acceso("ver"), Acceso("calcular"), Acceso("revisar", EstadoAccesoReservado.Suspendido)],
            CustodiasAcceso = [],
        };
        Assert.Equal(["*", "planilla.ver"], PermisosEfectivos.De(admin));

        // Admin solo con el rol admin: "*" y nada reservado.
        Assert.Equal(["*"], PermisosEfectivos.De(Con(RolAdmin(), Acceso("ver"))));

        // Plataforma: "*" (el "*" no cubre reservados en el front).
        Assert.Equal(["*"], PermisosEfectivos.De(new Usuario { Id = 2, InstitucionId = null }));
    }

    [Fact]
    public void Clave_temporal_niega_reservados_aunque_haya_permiso_y_confirmacion()
    {
        var u = Con(RolConPermiso(("planilla", "ver"), ("personas", "ver")), Acceso("ver"));
        u.DebeCambiarClave = true;
        Assert.False(_auth.Puede(u, "planilla", "ver"));
        Assert.False(_auth.Puede(u, "planilla", "ver", institucionId: Inst));
        // Los recursos no reservados no cambian (el gate de cambio de clave es otra capa).
        Assert.True(_auth.Puede(u, "personas", "ver"));

        u.DebeCambiarClave = false;
        Assert.True(_auth.Puede(u, "planilla", "ver"));
    }

    [Fact]
    public void PermisosEfectivos_con_clave_temporal_no_incluye_reservados()
    {
        var u = Con(RolConPermiso(("personas", "ver"), ("planilla", "ver")), Acceso("ver"));
        u.DebeCambiarClave = true;
        Assert.Equal(["personas.ver"], PermisosEfectivos.De(u));

        var admin = new Usuario
        {
            Id = 1,
            InstitucionId = Inst,
            DebeCambiarClave = true,
            Roles = [new UsuarioRol { Rol = RolAdmin() }, new UsuarioRol { Rol = RolConPermiso(("planilla", "ver")) }],
            AccesosReservados = [Acceso("ver")],
        };
        Assert.Equal(["*"], PermisosEfectivos.De(admin));
    }

    [Fact]
    public void PermisosEfectivos_rol_comun_excluye_reservados_no_confirmados()
    {
        var u = Con(RolConPermiso(("personas", "ver"), ("planilla", "ver"), ("planilla", "calcular")), Acceso("calcular"));
        Assert.Equal(["personas.ver", "planilla.calcular"], PermisosEfectivos.De(u));
    }
}
