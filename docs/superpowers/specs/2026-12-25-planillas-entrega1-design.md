# Planillas en Gente 360: diseño técnico de la entrega 1

25 dic 2026 · @Alberto

La entrega 1 calcula la planilla ordinaria en precálculo, sin pagar todavía. Se construye en cuatro incrementos, del Inc 28 al Inc 31. El primero no depende de carrera profesional y puede iniciar de inmediato.

## Alcance e incrementos

Las 21 historias de la [entrega 1](https://claude.ai/artifact/QVvRUeifSBr5BK7AyXSgeQ) se dividen así:

| Incremento | Resultado verificable | Historias HU-PLA | Depende de |
| --- | --- | --- | --- |
| Inc 28. Cimientos | Módulo activable, accesos protegidos, parámetros legales y conceptos versionados | 01, 02, 04, 55, 56, 58, 60 | Nada |
| Inc 29. Personas e insumos | Cada persona con esquema salarial, cuenta, créditos y novedades | 05, 07, 08, 09, 10, 11 | Inc 28; catálogo de jornada y novedades del Inc 27 |
| Inc 30. Motor | Precálculo completo y explicado | 03, 13, 14, 15, 20 | Inc 29 |
| Inc 31. Novedades de tiempo | Incapacidades, permisos, ausencias y horas extra | 16, 17, 18 | Inc 30; asistencia diaria |

Quedan fuera de la entrega 1: rebajos, embargos, retroactivos, aprobación, cierre, archivo bancario y SICERE. Ninguna pantalla debe sugerir que el precálculo autoriza un pago.

## Coordinación con carrera profesional

El diseño y el plan del Inc 27, en la rama `feat/carrera-profesional`, tratan planillas como un sistema externo. Al ser un módulo de Gente 360, conviene ajustar cuatro puntos antes de construirlos:

| Punto | Situación | Propuesta |
| --- | --- | --- |
| Catálogo `Jornada` | El plan crea esa entidad, pero ya existe `Asistencia.Jornada`, con la tabla `jornada` | Llamarla `JornadaLaboral`, con la tabla `jornada_laboral` |
| Novedades de puntos | Se entregan por CSV | Planillas lee `NovedadCarrera` directamente; el CSV queda para instituciones con planilla externa |
| Valor del punto | `ValorPuntoCarrera` pertenece a carrera | Conservarlo allí como única fuente; planillas no lo duplica |
| Activación | `ModoActivacion` propio de carrera | Usar la activación general del módulo; `ModoActivacion` solo distingue completo o histórico |

El primer punto es el único urgente, porque afecta la tarea 3 del plan. La frase «Gente 360 no calcula nómina» también debe actualizarse en el diseño del Inc 27.

## Arquitectura

El módulo vive en la misma solución y base de datos, pero con frontera propia.

*Diagram: Planillas lee los insumos, los congela y calcula sin modificarlos (Arquitectura de cálculo, de los insumos al precálculo)*

Gente 360, solo lectura · Persona, nombramiento, plaza y cese · Carrera, incapacidades, permisos y extras\
Parámetros con vigencia · Nacionales: cargas, renta y mínimos · Institucionales: régimen y excepciones\
Copia de insumos por persona · Guarda lo leído y su huella · Un cambio posterior no altera el resultado\
Conceptos versionados · Fórmula, norma y efectos en cada base · Aprobados por una segunda persona\
Motor de cálculo, en segundo plano · Pagos, bases, cargas, renta y neto; un error en una persona no detiene a las demás\
Precálculo repetible: una línea por concepto, con su explicación

| Decisión | Motivo | Costo aceptado |
| --- | --- | --- |
| Esquema PostgreSQL `planilla` | Separa los datos salariales y sus permisos | La prueba de no fuga debe revisar también este esquema; hoy solo revisa `public` |
| `PlanillasDbContext` propio, con migraciones propias | Impide consultas accidentales desde otros módulos y evita conflictos con el Inc 27 y asistencia | Dos contextos; las llaves hacia `persona` se declaran por SQL |
| Lectura mediante `IFuenteInsumos` | Permite sustituir Gente 360 por archivo o API en la entrega 2 | Una capa adicional |
| Motor sin acceso a la base de datos | Cada fórmula se prueba en milisegundos con casos conocidos | Los insumos se arman antes de calcular |
| Cola en tabla, atendida por `PlanillasWorker` | Sigue el patrón de los workers actuales y sobrevive a un reinicio | Sin infraestructura nueva, pero con un solo nivel de prioridad |

El código se ubica en carpetas `Planillas` de los proyectos `Dominio`, `Infraestructura` y `Api`, y en `features/planillas` del frontend.

## Acceso y activación

El código actual no cumple dos reglas aprobadas: quien administra la institución obtiene todos los permisos, y el módulo inactivo no se bloquea. El Inc 28 corrige ambas.

### Permisos reservados

`AutorizacionServicio.Puede` aprueba todo a un rol con `EsAdmin` y a la administración de la plataforma. Para los recursos reservados se agregan estas reglas:

1. Una lista `RecursosReservados` contiene `planilla`; las entregas siguientes agregarán `judicial`, `dietas` y `viaticos`.
2. En esos recursos, `Puede` exige el permiso explícito. No aplica la excepción de administración.
3. `PermisosEfectivos` devuelve `*` más los permisos reservados que la persona sí tiene. En el frontend, `*` deja de cubrir los reservados.
4. Al activar el módulo se designan dos personas custodias. Ellas autorizan accesos, pero no ven salarios por esa función.
5. Puede exige además que una persona custodia haya confirmado el acceso. Quien custodia no administra roles ni usuarios y no confirma el suyo. Restablecer una clave suspende el acceso confirmado.

Sin la regla 5, quien administra podría asignarse el permiso a sí mismo y anular la separación.

| Permiso de la entrega 1 | Permite |
| --- | --- |
| `planilla.ver` | Consultar cálculos y datos salariales |
| `planilla.calcular` | Registrar novedades y ejecutar el precálculo |
| `planilla.configurar` | Proponer parámetros, conceptos y calendario |
| `planilla.revisar` | Aprobar lo que otra persona propuso |

### Activación del módulo

- Un filtro `RequiereModulo("planillas")` responde 403 en todo el grupo `/planillas`; un guard de Angular y el menú aplican la misma regla.
- Solo la administración de la plataforma activa o desactiva planillas. `PUT /parametrizacion/modulos` rechaza ese cambio si lo intenta la institución.
- Al desactivar, los datos se conservan. La consulta de comprobantes se habilitará con ellos en la entrega 2.

⚠️ No debe aplicarse todavía el bloqueo a los ocho módulos existentes. Las instituciones de demostración tienen guardados solo `expediente` y `personas`, aunque usan los demás; bloquearlos les quitaría funciones. Primero hay que completar esas listas.

## Modelo de datos

Salvo las nacionales, todas las tablas llevan `institucion_id`, la política `aislamiento_institucion` y llaves compuestas. Los montos usan `numeric(18,2)` y las tasas, `numeric(9,6)`.

| Tabla | Contenido principal | Inc |
| --- | --- | --- |
| `parametro_nacional` | Código, valor o tramos en JSON, vigencia, norma, estado, quién propone y quién aprueba | 28 |
| `parametro_institucion` | Excepción o valor propio, con la misma estructura y su respaldo | 28 |
| `configuracion_planilla` | Tipo de institución, periodo de aguinaldo, frecuencia de pago, redondeo y validaciones pendientes | 28 |
| `concepto`, `concepto_version` | Naturaleza, fórmula, orden, cuatro efectos, norma y vigencia | 28 |
| `custodio_acceso`, `acceso_reservado` | Personas custodias y accesos confirmados o suspendidos; quedan en el esquema public, como seguridad general | 28 |
| `periodo_pago` | Fechas del periodo, corte de novedades, pago y estado | 29 |
| `perfil_pago` | Persona, esquema global o compuesto, régimen de pensión y vigencia | 29 |
| `componente_persona` | Anualidades y otros componentes, con monto, respaldo y vigencia | 29 |
| `cuenta_pago` | IBAN cifrado, últimos cuatro dígitos, vigencia y revisión | 29 |
| `credito_fiscal` | Dependiente, tipo, vigencia y documento | 29 |
| `novedad` | Origen, identificador de origen, versión, fecha de rige y estado | 29 |
| `corrida` | Periodo, grupo, estado, avance, versión del motor y solicitante | 30 |
| `resultado_persona` | Copia de insumos, huella, totales y error, si existe | 30 |
| `resultado_linea` | Concepto, base, cantidad, tasa, monto y explicación | 30 |

Reglas que protege la base de datos:

- Dos vigencias aprobadas del mismo parámetro, concepto o perfil no pueden traslaparse, mediante una restricción de exclusión como la de `nombramiento`.
- Una novedad no se duplica: origen, identificador y versión forman una llave única.
- Un parámetro aprobado no se edita ni se elimina; se cierra su vigencia y se crea otro.
- `parametro_nacional` no lleva `institucion_id`. Todas las instituciones lo leen; solo la administración de la plataforma puede escribirlo.
- La bitácora general guarda la acción y el identificador, nunca montos ni cuentas, porque la consultan personas sin acceso a salarios.
- El IBAN se cifra con un propósito de llave distinto del usado para el doble factor.
- La administración de la plataforma no tiene `institucion_id` en su sesión, por lo que la política le devuelve cero filas salariales. En esta entrega no habrá acceso de soporte; el acceso temporal autorizado se diseña antes de producción.

## Motor de cálculo

El motor recibe los insumos de una persona, los parámetros y los conceptos vigentes, y devuelve líneas con su explicación. Con las mismas entradas siempre produce el mismo resultado.

1. **Tramos.** Divide el periodo cada vez que cambia el nombramiento, el salario, la jornada, un punto o una ausencia.
2. **Pagos.** Calcula cada concepto por tramo: monto mensual × jornada × días ÷ 30.
3. **Bases.** Suma los pagos según sus cuatro efectos: cotiza, renta, aguinaldo y salario escolar.
4. **Cargas.** Aplica cada tasa por separado y redondea cada línea.
5. **Renta.** Aplica los tramos al bruto mensual y resta los créditos, sin bajar de cero.
6. **Neto y alertas.** Bloquea netos negativos, cuentas ausentes y parámetros sin validar.

| Regla | Definición |
| --- | --- |
| Redondeo | Dos decimales, mitad hacia arriba, en cada línea; el total es la suma de líneas ya redondeadas |
| Mes | 30 días, también en meses de 28 o 31; un mes completo siempre paga el monto mensual |
| Salario a una fecha | Último `MovimientoPlaza` con fecha igual o anterior; no el valor actual de la plaza |
| Salario global | Rechaza anualidades, carrera profesional y otros componentes excluidos |
| Hora extra | Salario total del día trabajado ÷ divisor × factor × horas; ignora `CostoEstimado` |
| Pago quincenal | La primera quincena retiene la mitad de la renta proyectada; la segunda ajusta al total real |
| Recalcular | Crea una corrida nueva y deja la anterior como sustituida, nunca suma sobre ella |

### Fórmulas

Las fórmulas usan un lenguaje cerrado: cuatro operaciones, `min`, `max`, `si`, `redondear` y variables de un catálogo. El sistema las interpreta y nunca ejecuta código. Al guardar, rechaza variables inexistentes, tipos incompatibles y referencias circulares entre conceptos.

### Ejecución

El worker toma una corrida con `FOR UPDATE SKIP LOCKED`, fija la institución antes de abrir la conexión y confirma persona por persona. Si se interrumpe, continúa con las pendientes. La meta es calcular 1.000 personas en menos de cinco minutos.

## API y pantallas

| Pantalla | Rutas de API | Permiso | Inc |
| --- | --- | --- | --- |
| Normativa nacional | `/plataforma/planillas/parametros` | Administración de la plataforma | 28 |
| Parámetros de la institución | `/planillas/parametros`, `/planillas/configuracion` | `configurar`; aprueba `revisar` | 28 |
| Conceptos | `/planillas/conceptos`, `/{id}/versiones` | `configurar`; aprueba `revisar` | 28 |
| Accesos pendientes | `/planillas/accesos` | Persona custodia | 28 |
| Calendario | `/planillas/periodos` | `configurar` | 29 |
| Personas y novedades | `/planillas/personas`, `/planillas/novedades` | `ver`; registra `calcular` | 29 |
| Mi cuenta y mis créditos | `/mi-planilla/cuenta`, `/mi-planilla/creditos` | Persona titular, con reautenticación | 29 |
| Precálculo | `/planillas/corridas`, `/{id}/resultados` | `calcular`; consulta `ver` | 30 |
| Detalle por persona | `/planillas/resultados/{id}` | `ver`, con registro en bitácora | 30 |

El detalle responde tres preguntas en cada línea: de dónde salió el dato, qué regla se aplicó y qué cambió respecto del cálculo anterior.

## Casos de referencia

Estos resultados se calcularon con un guion independiente y serán pruebas automáticas del motor. Usan las tasas de 2026–2028 y los tramos de renta de 2027, en colones.

| Caso | Bruto | Cargas de la persona | Renta | Neto | Cargas patronales |
| --- | --- | --- | --- | --- | --- |
| Límite exento | 923.000,00 | 99.960,90 | 0,00 | 823.039,10 | 247.640,90 |
| Salario medio | 1.500.000,00 | 162.450,00 | 65.000,00 | 1.272.550,00 | 402.450,00 |
| Igual, con dos hijos y cónyuge | 1.500.000,00 | 162.450,00 | 58.960,00 | 1.278.590,00 | 402.450,00 |
| Tramo superior | 5.000.000,00 | 541.500,00 | 733.500,00 | 3.725.000,00 | 1.341.500,00 |
| Ingreso el día 16, salario de 1.200.000 | 600.000,00 | 64.980,00 | 0,00 | 535.020,00 | 160.980,00 |
| Compuesto: base 800.000, anualidades 120.000 y 17 puntos | 958.641,00 | 103.820,83 | 3.564,10 | 851.256,07 | 257.203,39 |
| Prueba de redondeo | 987.654,33 | 106.962,96 | 6.465,43 | 874.225,94 | 264.987,66 |

Otros casos obligatorios:

- **Quincenas:** salario de ₡1.500.000 y ₡75.000 de extras en la segunda quincena. La renta es ₡32.500 y luego ₡43.750, para un total de ₡76.250.
- **Punto que vence el día 15:** 10 puntos pagan ₡11.365, la mitad del mes.
- **Incapacidad de cinco días de la CCSS:** con ₡900.000 mensuales y sin complemento, el patrono paga ₡795.000: 25 días laborados y tres días al 50 %.
- **Aislamiento:** una persona de otra institución y un rol administrador sin permiso reservado no obtienen ningún monto.

## Construcción del Inc 28

Cada tarea inicia con sus pruebas en rojo y termina con un commit, según el método del repositorio. El plan detallado las ordena así: 1, 3, 4, 2, 5, 6, 7 y 8, porque activar el módulo exige designar antes a las personas custodias.

| Tarea | Entregable | Prueba que la da por terminada |
| --- | --- | --- |
| 1. Base del módulo | Esquema `planilla`, `PlanillasDbContext`, migración inicial y permisos del rol de base de datos | La prueba de no fuga revisa ambos esquemas y falla si falta una política |
| 2. Activación | `RequiereModulo`, cambio exclusivo de plataforma, menú y guard | Módulo inactivo: 403 en la API y sin menú; al desactivar se conservan los datos |
| 3. Permisos reservados | `RecursosReservados`, cambios en `Puede`, `PermisosEfectivos` y frontend | Administración recibe 403 en planillas y conserva todo lo demás |
| 4. Custodia de accesos | Designación y confirmación por segunda persona | Nadie puede otorgarse el permiso, por rol ni por asignación |
| 5. Parámetros nacionales | Vigencias, norma, aprobación y aviso a instituciones | Rechaza traslapes y autoaprobación; devuelve el valor vigente en cada fecha |
| 6. Configuración institucional | Paquetes por tipo, excepciones y lista de pendientes | Una autónoma propone diciembre a noviembre; una exoneración exige norma |
| 7. Conceptos | Versiones, efectos y norma | Cambiar un efecto crea una versión y conserva la anterior |
| 8. Pantallas | Normativa, parámetros, conceptos y accesos | Pruebas de componentes y recorrido completo con dos usuarios |

La tarea 3 modifica la autorización de todo Gente 360. Requiere ejecutar la batería completa de pruebas y una revisión de seguridad antes de integrarse.

Los valores de 2027 se cargan como propuestos. Una segunda persona los aprueba contra la norma oficial; el código no contiene ninguno.

## Decisiones por confirmar

Ninguna impide iniciar el Inc 28; cada una indica cuándo se necesita.

| Decisión | Propuesta | Necesaria para |
| --- | --- | --- |
| Quiénes serán las dos personas custodias en el IFAM | Una de Recursos Humanos y otra de Finanzas | Activar el piloto |
| Frecuencia de pago del IFAM | Configurable; confirmar si es mensual o quincenal | Inc 29 |
| Fuente del salario si la plaza y su categoría difieren | Usar la plaza, alertar y bloquear hasta corregir | Inc 29 |
| Mes de 30 días para proporcionales | Contrastarlo con dos planillas reales | Inc 30 |
| Renta en meses de ingreso o cese | Tramos mensuales completos, sin proporcionarlos | Inc 30 |
| Complemento por incapacidad | Desactivado hasta contar con respaldo | Inc 31 |
| Integración de `feat/asistencia-mejoras` | Integrarla antes, porque guarda el resultado diario | Inc 31 |

El riesgo principal es calcular con datos incompletos. La jornada y el motivo de cese son texto libre, y los componentes salariales aún no existen por persona. Por eso el Inc 29 incluirá un reporte de datos faltantes antes del primer cálculo.

## Fuentes

- [Sistema de planillas del sector público](https://claude.ai/artifact/QVvRUeifSBr5BK7AyXSgeQ), con la normativa y las 60 historias
- [Carrera profesional en Gente 360](https://claude.ai/artifact/UoaTpK5VDyiQZk2yx4AZnV)
- Código y documentos del repositorio Gente 360, ramas `main`, `feat/carrera-profesional` y `feat/asistencia-mejoras`, leídos el 25 de diciembre de 2026 sin ejecutar el sistema
