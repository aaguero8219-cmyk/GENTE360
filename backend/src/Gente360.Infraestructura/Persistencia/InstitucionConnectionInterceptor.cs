using System.Data.Common;
using Gente360.Dominio.Instituciones;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Gente360.Infraestructura.Persistencia;

/// <summary>
/// En CADA apertura de conexion fija app.institucion_id (o lo resetea si no hay institucion),
/// para que una conexion reutilizada del pool nunca conserve el valor de otra peticion.
/// </summary>
public sealed class InstitucionConnectionInterceptor(IContextoInstitucion contexto) : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = Crear(connection);
        cmd.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var cmd = Crear(connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand Crear(DbConnection connection)
    {
        var cmd = connection.CreateCommand();
        var id = contexto.InstitucionId;
        if (id is null)
        {
            cmd.CommandText = "RESET app.institucion_id";
        }
        else
        {
            // set_config admite parametros (SET no); false = valor de sesion.
            cmd.CommandText = "SELECT set_config('app.institucion_id', @id, false)";
            var p = cmd.CreateParameter();
            p.ParameterName = "id";
            p.Value = id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            cmd.Parameters.Add(p);
        }
        return cmd;
    }
}
