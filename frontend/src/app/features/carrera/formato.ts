/** Formato es-CR para fechas ISO (dd/mm/aaaa), numeros y montos en colones. */
export function fechaCR(iso?: string | null): string {
  if (!iso) return '\u2014';
  const [a, m, d] = iso.slice(0, 10).split('-');
  return `${d}/${m}/${a}`;
}
export function numeroCR(n: number | null | undefined, dec = 2): string {
  return (n ?? 0).toLocaleString('es-CR', { minimumFractionDigits: 0, maximumFractionDigits: dec });
}
export function colonesCR(n: number | null | undefined): string {
  return '\u20a1' + numeroCR(n, 2);
}
