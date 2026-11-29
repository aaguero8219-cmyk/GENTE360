# Despliegue

## Precondiciones de despliegue

- **Key ring de Data Protection (`DataProtection:Ruta`)**: el directorio contiene el key ring que cifra los secretos TOTP
  (`usuario.totp_secret`) en **XML en claro**. La proteccion en reposo depende por completo de las ACL del directorio, por lo que:
  - DEBE tener ACL restringidas (solo la cuenta de servicio de la API);
  - DEBE respaldarse (fuera del servidor y con el mismo nivel de proteccion);
  - DEBE ser estable entre reinicios e instancias (misma ruta/volumen compartido para todas las instancias);
  - perderlo o rotarlo sin conservar las llaves invalida TODOS los secretos MFA enrolados (los usuarios deberian re-enrolarse).
  - Fuera de Development/Testing la API no arranca sin esta ruta, ni si no se puede crear/escribir en ella.
  - Proteger las llaves con certificado/DPAPI/KMS (`ProtectKeysWith*`) es una decision de despliegue pendiente.
- El rol de BD `gente360_app` NO debe tener BYPASSRLS.
