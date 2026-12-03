namespace Gente360.Dominio.Notificaciones;

public enum SeveridadNotificacion { Info, Aviso, Error }

/// <summary>Canales extra al in-app (que es implicito).</summary>
public enum CanalEntrega { Correo, Push }

public enum EstadoEntrega { Pendiente, Enviada, Fallida, Omitida }
