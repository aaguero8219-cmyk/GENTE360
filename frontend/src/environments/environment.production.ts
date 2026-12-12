export const environment = {
  production: true,
  // Relativo: se asume un proxy inverso del mismo origen (p. ej. IIS/nginx enruta /api al backend).
  // La base real se define en cada despliegue; no apunta a localhost.
  apiBase: '/api',
  // En produccion NO hay accesos demo (misma forma que el entorno de dev, lista vacia).
  demo: [] as { etiqueta: string; detalle: string; correo: string; contrasena: string; institucion: string }[],
};
