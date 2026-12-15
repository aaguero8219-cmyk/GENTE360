namespace Gente360.Dominio.Expediente;

public static class EstadoCivil
{
    public const string Soltero = "soltero";
    public const string Casado = "casado";
    public const string UnionLibre = "union_libre";
    public const string Divorciado = "divorciado";
    public const string Viudo = "viudo";
    public const string Separado = "separado";

    public static readonly IReadOnlyList<string> Validos = [Soltero, Casado, UnionLibre, Divorciado, Viudo, Separado];
}

public static class Sexo
{
    public const string Femenino = "femenino";
    public const string Masculino = "masculino";
    public const string NoIndica = "no_indica";

    public static readonly IReadOnlyList<string> Validos = [Femenino, Masculino, NoIndica];
}

public static class Parentesco
{
    public const string Hijo = "hijo";
    public const string Conyuge = "conyuge";
    public const string Padre = "padre";
    public const string Madre = "madre";
    public const string Otro = "otro";

    public static readonly IReadOnlyList<string> Validos = [Hijo, Conyuge, Padre, Madre, Otro];
}

public static class TipoDiscapacidad
{
    public const string Fisica = "fisica";
    public const string Visual = "visual";
    public const string Auditiva = "auditiva";
    public const string Cognitiva = "cognitiva";
    public const string Psicosocial = "psicosocial";
    public const string Multiple = "multiple";
    public const string Otra = "otra";

    public static readonly IReadOnlyList<string> Validos = [Fisica, Visual, Auditiva, Cognitiva, Psicosocial, Multiple, Otra];
}
