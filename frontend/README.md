# Gente 360 — Frontend

Angular 22, componentes standalone con signals, SCSS, sin zone.js (zoneless).

## Comandos

```
npm install
npm start                     # ng serve en http://localhost:4200
npm run build                 # ng build
npx ng test --no-watch        # pruebas headless, una sola orden
```

## Pruebas

Runner: **Vitest** (builder `@angular/build:unit-test`) sobre **jsdom**; no abre navegador.
Comando exacto: `cd frontend && npx ng test --no-watch`

## Aliases (tsconfig.json)

`@env/*` -> `src/environments/*`, `@core/*` -> `src/app/core/*`,
`@shared/*` -> `src/app/shared/*`, `@features/*` -> `src/app/features/*`.

## Backend

`environment.apiBase` = `https://localhost:5002` (HTTPS de desarrollo; HTTP alterno `http://localhost:5000`).
