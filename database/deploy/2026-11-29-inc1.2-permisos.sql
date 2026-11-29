-- Incremento 1.2 - Otorgar permisos finos a un rol NO-admin (idempotente).
--
-- Contexto: el catalogo de permisos existe (personas.ver, personas.editar,
-- personas.ver.todas, expediente.ver/editar, usuarios.ver/editar, roles.ver/editar,
-- bitacora.ver, catalogos.editar), pero hoy solo lo ejerce el bypass de admin
-- (rol con es_admin = true). Para que un rol NO-admin (p. ej. "RRHH") pueda usar
-- la gestion de usuarios o ver toda la poblacion de su institucion (RF-SEG-02),
-- hay que asignarle los permisos con este script.
--
-- Ejecutar como el rol ADMINISTRADOR de la base (el mismo que corre migraciones),
-- NO como gente360_app (que tiene INSERT revocado sobre 'permiso' y RLS).
-- Es idempotente: se puede correr varias veces sin duplicar.
--
-- Ajuste los valores del bloque WHERE (nombre del rol y codigo de institucion) y
-- la lista de permisos del bloque IN segun lo que necesite cada rol.

WITH objetivo AS (
    SELECT r.id AS rol_id, r.institucion_id
    FROM rol r
    JOIN institucion i ON i.id = r.institucion_id
    WHERE r.nombre = 'RRHH'          -- <-- nombre del rol destino
      AND i.codigo = 'ifam'          -- <-- codigo de la institucion
      AND r.es_admin = false         -- nunca tocar roles admin (ya tienen todo)
),
permisos AS (
    SELECT p.id
    FROM permiso p
    WHERE (p.recurso, p.accion) IN (
        ('personas', 'ver.todas'),   -- alcance total de poblacion (RF-SEG-02)
        ('usuarios', 'ver'),         -- ver la pantalla de Usuarios
        ('usuarios', 'editar')       -- ligar usuario<->persona
        -- agregue aqui mas pares (recurso, accion) segun el rol
    )
)
INSERT INTO rol_permiso (rol_id, permiso_id, institucion_id)
SELECT o.rol_id, pm.id, o.institucion_id
FROM objetivo o
CROSS JOIN permisos pm
WHERE NOT EXISTS (
    SELECT 1 FROM rol_permiso rp
    WHERE rp.rol_id = o.rol_id AND rp.permiso_id = pm.id
);

-- Verificacion (opcional): permisos efectivos del rol.
-- SELECT r.nombre, p.recurso || '.' || p.accion AS permiso
-- FROM rol r
-- JOIN rol_permiso rp ON rp.rol_id = r.id
-- JOIN permiso p ON p.id = rp.permiso_id
-- JOIN institucion i ON i.id = r.institucion_id
-- WHERE r.nombre = 'RRHH' AND i.codigo = 'ifam'
-- ORDER BY permiso;
