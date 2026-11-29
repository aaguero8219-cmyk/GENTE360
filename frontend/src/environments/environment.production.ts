export const environment = {
  production: true,
  // Relativo: se asume un proxy inverso del mismo origen (p. ej. IIS/nginx enruta /api al backend).
  // La base real se define en cada despliegue; no apunta a localhost.
  apiBase: '/api',
};
