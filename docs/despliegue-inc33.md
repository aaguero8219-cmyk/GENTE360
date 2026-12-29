# Despliegue del Inc 33.1: base de pago

Calendario de pagos, esquema salarial, cuenta de pago y créditos fiscales. Todavía no calcula ni paga.
Diseño comentable: https://claude.ai/artifact/YUSbEQ8SpxDSk1uo8S4Znd

## 1. Antes de desplegar

- Respaldar la base de datos.
- **Respaldar las llaves de cifrado** (`DataProtection:Ruta`) e incluirlas en el respaldo periódico. Las cuentas se guardan
  cifradas con ellas: si se pierden, no se recuperan y cada persona debe registrar su cuenta otra vez.

## 2. Migración

`Inc33BasePago`, contexto `PlanillasDbContext`, con el mismo comando de `docs/despliegue-inc28.md`, paso 2. No siembra datos.

| Cambio | Reglas en la base de datos |
| --- | --- |
| `periodo_pago` | Periodos continuos, sin traslapes ni días sin cubrir. Solo cambian el corte, el pago y el estado |
| `perfil_pago`, `cuenta_pago`, `credito_fiscal` | Otra persona aprueba; nadie resuelve lo propio; lo aprobado solo se cierra; sin traslapes |
| `cuenta_pago` | Rechaza un IBAN sin cifrar |
| `credito_fiscal` | Un solo cónyuge vigente a la vez |
| `concepto.origen` | Agrega `SalarioBase` y `SalarioGlobal`, uno de cada uno por institución |

Las cuatro tablas llevan `aislamiento_institucion` y ninguna otorga DELETE a la aplicación. `Down` elimina las cuatro tablas
con sus datos y devuelve a `General` los conceptos de salario.

## 3. Permisos

Sin permisos nuevos.

| Pantalla | Permiso |
| --- | --- |
| Mi planilla | Ninguno: módulo activo y usuario ligado a un funcionario. Registrar la cuenta pide la clave |
| Personas de planilla | `planilla.ver`; proponer el esquema, `planilla.calcular` |
| Por revisar | `planilla.revisar` |
| Calendario de pagos | `planilla.ver`; generar y ajustar, `planilla.configurar` |

## 4. Puesta en marcha por institución

1. Definir la frecuencia de pago en «Configuración de planilla».
2. Generar el calendario del año y ajustar a mano los pagos que coincidan con feriados.
3. Proponer y aprobar los conceptos de salario base y de salario global.
4. Proponer el esquema de cada persona y aprobarlo con otra.
5. Pedir a las personas que registren su cuenta y sus créditos en «Mi planilla».

Para aprobar una cuenta, quien revisa la escribe otra vez desde el documento de respaldo. El sistema la compara y nunca la
muestra completa.

## 5. Límites de esta entrega

- El respaldo se registra como referencia de texto; todavía no se adjunta el archivo.
- El sistema no comprueba los requisitos legales de cada crédito (edad, estudios, discapacidad): los valida quien revisa. El
  cierre automático se activará cuando se confirmen con la norma vigente.
- El aviso previo al corte de novedades se incluirá en la entrega 33.3.

## 6. Cambio que se nota en todo el sistema

Los avisos de error usaban el estilo `n-er`, que nunca se había definido: se veían sin color. Ahora se muestran en rojo en
todas las pantallas de Gente 360, también en modo oscuro.
