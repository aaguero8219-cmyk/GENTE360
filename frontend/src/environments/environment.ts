export const environment = {
  production: false,
  // Backend .NET (desarrollo). Correr la API con: dotnet run --urls http://localhost:5000
  apiBase: 'http://localhost:5000',
  // SOLO DEMO (dev). Accesos de un clic por perfil; NO se incluye en el build de produccion
  // (ver environment.production.ts, que deja la lista vacia). Credenciales desechables de QA.
  demo: [
    { etiqueta: 'Administrador', detalle: 'Acceso total y configuración', correo: 'admin@ifam.dev', contrasena: 'dW32xMk29FdsjamTr6dG-9a', institucion: 'ifam' },
    { etiqueta: 'Directora (DG)', detalle: 'Aprueba todo · vista de dirección', correo: 'director@ifam.dev', contrasena: 'qmul4MKnvcmr', institucion: 'ifam' },
    { etiqueta: 'Jefa de RH', detalle: 'Las 4 bandejas de aprobación', correo: 'rrhh@ifam.dev', contrasena: '57pV3MQv3Rqi', institucion: 'ifam' },
    { etiqueta: 'Jefatura de TI', detalle: 'Propone y aprueba a su equipo', correo: 'jefe@ifam.dev', contrasena: 'JknCmPayMgy5VMmTacfB-9a', institucion: 'ifam' },
    { etiqueta: 'Funcionario', detalle: 'Autoservicio · mis solicitudes', correo: 'empleado@ifam.dev', contrasena: '7mQRrNxHTb16', institucion: 'ifam' },
  ] as { etiqueta: string; detalle: string; correo: string; contrasena: string; institucion: string }[],
};
