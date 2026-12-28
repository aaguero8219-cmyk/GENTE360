/** Utilidades de las specs de planillas (no se usan en la aplicacion). */

export function jwt(payload: object): string {
  const b64 = (o: object) => btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64(payload)}.x`;
}

export async function esperar(f: { whenStable(): Promise<unknown> }): Promise<void> {
  await new Promise((r) => setTimeout(r));
  await f.whenStable();
}

export function botones(el: HTMLElement): HTMLButtonElement[] {
  return [...el.querySelectorAll<HTMLButtonElement>('button')];
}

export function pulsar(el: HTMLElement, texto: string): void {
  const b = botones(el).find((x) => x.textContent?.includes(texto));
  if (!b) throw new Error(`No hay boton con el texto ${texto}`);
  b.click();
}

/** Escribe en un input/select/textarea por id y dispara el evento que escucha ngModel. */
export function llenar(el: HTMLElement, id: string, v: string): void {
  const i = el.querySelector<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>('#' + id);
  if (!i) throw new Error(`No hay campo #${id}`);
  i.value = v;
  i.dispatchEvent(new Event(i.tagName === 'SELECT' ? 'change' : 'input'));
}
