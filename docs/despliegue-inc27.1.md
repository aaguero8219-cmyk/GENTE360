# Despliegue del Inc 27.1: cierre del trámite de carrera profesional

Reúne la entrega A (el trámite funciona de principio a fin) y la entrega B (operación).

## 1. Antes de desplegar

- Respaldar la base de datos.
- Exportar la lista de jornadas de cada institución: la primera migración borra su proporción.

## 2. Migraciones

Se aplican con el contexto `Gente360DbContext`, en este orden:

| Migración | Efecto |
| --- | --- |
| `Inc271JornadaProporcion` | La proporción de la jornada admite «sin confirmar». **Todas las jornadas existentes quedan sin confirmar**, porque el valor anterior (1) era automático y nadie lo había revisado |
| `Inc271CadenaPlazo` | Crea `aprobacion_carrera` (aislada por institución) y agrega `plazo_devolucion_dias` a los parámetros: 10 días, de 1 a 90 |

Las solicitudes presentadas antes de `Inc271CadenaPlazo` no tienen pasos copiados y se resuelven sin cadena, aunque la institución ya tuviera una configurada.

## 3. Permisos

| Permiso | Para quién |
| --- | --- |
| `carrera.ver` | Consultar la carrera de otras personas en su expediente. También lo necesita quien aprueba un paso, para que el menú le muestre «Solicitudes de carrera» |
| `carrera.gestionar` | Estudiar, calcular, devolver, exportar novedades y marcar puntos sin vencimiento |
| `carrera.resolver` | Aprobar o denegar solicitudes y resolver recursos |
| `carrera.configurar` | Parámetros, reglas, valor del punto y cadena |
| `atestados.verificar` | Verificar atestados y reabrirlos al devolver una solicitud |
| `personas.editar` | Asignar la jornada de los nombramientos |

Quien estudia una solicitud no puede aprobarla ni resolverla. Quien la denegó no puede resolver el recurso. Se necesitan al menos **tres personas distintas**: una que estudie, una que resuelva y otra para los recursos.

## 4. Puesta en marcha

1. **Jornadas.** En el catálogo, indicar el porcentaje de cada jornada. En «Jornada de nombramientos», asignarla a los nombramientos y plazas.
2. **Reglas de puntaje.** Revisarlas contra la norma que aplica a la institución.
3. **Valor del punto.** Registrar el vigente con su resolución.
4. **Cadena de aprobación (opcional).** Definirla en la configuración de acciones de personal y elegirla en la de carrera. El último paso es la resolución: esa persona necesita `carrera.resolver`; la pantalla avisa si no lo tiene.
5. **Plazo de devolución.** Confirmar el de la institución.
6. **Modo «Solo histórico».** Cargar los puntos existentes, las evaluaciones y los salarios de referencia.
   - Para los puntos anteriores al 4 de diciembre de 2018 que siguen pagándose, indicar en el archivo su `ultimo_dia_pago` real o uno futuro. Si se omite, el sistema lo calcula con los años de la regla, los da por vencidos y ya no se pueden marcar «sin vencimiento».
   - Después de cargarlos, marcarlos en la pestaña «Carrera profesional» del expediente, con la resolución y el documento de continuidad.
7. **Conciliación.** Comparar los puntos cargados con lo que paga la planilla y corregir las diferencias.
8. **Modo «Completo».** Activarlo cuando la conciliación no tenga diferencias sin explicar.

## 5. Comprobación después de desplegar

- Presentar, estudiar y devolver una solicitud de prueba en QA, y aprobar otra.
- Consultar «Novedades a planilla» **sin exportar**: exportar marca las novedades como entregadas.

## 6. Reversión

- Revertir `Inc271CadenaPlazo` elimina los pasos de aprobación registrados; la bitácora los conserva.
- Revertir `Inc271JornadaProporcion` vuelve a poner proporción 1 (tiempo completo) en toda jornada sin confirmar.

## 7. Límites conocidos

- Si una resolución firmada digitalmente no se puede aplicar, se avisa a quienes tienen `carrera.resolver`, pero el sistema no ofrece un botón para reintentar: requiere atención técnica.
- Los puntos que harían superar el salario global quedan «por revisar» y no se aprueban.
