import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { DomSanitizer } from '@angular/platform-browser';

const ICONOS: Record<string, string> = {
  inicio: '<path d="M3 11l9-8 9 8"/><path d="M5 10v10h14V10"/>',
  personas: '<circle cx="9" cy="8" r="3.2"/><path d="M3 20c0-3.3 2.7-5.5 6-5.5s6 2.2 6 5.5"/><path d="M16 4.5a3 3 0 0 1 0 6"/><path d="M18.5 14.5c2 .8 3.5 2.6 3.5 5"/>',
  exp: '<path d="M5 3h9l5 5v13H5z"/><path d="M14 3v5h5"/><path d="M9 13h6M9 17h4"/>',
  doc: '<path d="M6 3h8l4 4v14H6z"/><path d="M13 3v5h5"/><path d="M9 17l1.8 1.8L14 15"/>',
  vac: '<rect x="3" y="4.5" width="18" height="16" rx="2.5"/><path d="M3 9h18M8 2.5v4M16 2.5v4"/><path d="M8 13l2.3 2.3L15 11"/>',
  flujo: '<circle cx="6" cy="6" r="2.5"/><circle cx="18" cy="6" r="2.5"/><circle cx="12" cy="18" r="2.5"/><path d="M8.5 6H15M6 8.5v3.5a3 3 0 0 0 3 3h1M18 8.5v3.5a3 3 0 0 1-3 3h-1"/>',
  auto: '<circle cx="12" cy="8" r="3.4"/><path d="M5 20c0-3.6 3.1-6 7-6s7 2.4 7 6"/>',
  rep: '<path d="M4 20V4"/><path d="M4 20h16"/><rect x="7" y="12" width="3" height="5"/><rect x="12" y="8" width="3" height="9"/><rect x="17" y="5" width="3" height="12"/>',
  param: '<path d="M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z"/><path d="M19.4 13a7.9 7.9 0 0 0 0-2l1.8-1.3-2-3.4-2 .8a7.6 7.6 0 0 0-1.8-1L15 3H9l-.4 2.1a7.6 7.6 0 0 0-1.8 1l-2-.8-2 3.4L4.6 11a7.9 7.9 0 0 0 0 2l-1.8 1.3 2 3.4 2-.8c.5.4 1.1.8 1.8 1L9 21h6l.4-2.1c.6-.3 1.2-.6 1.8-1l2 .8 2-3.4z"/>',
  seg: '<path d="M12 3l7 3v5c0 4.5-3 8-7 10-4-2-7-5.5-7-10V6z"/><path d="M9.2 12l2 2 3.6-3.8"/>',
  ia: '<path d="M12 3v3M12 18v3M3 12h3M18 12h3M5.5 5.5l2 2M16.5 16.5l2 2M18.5 5.5l-2 2M7.5 16.5l-2 2"/><circle cx="12" cy="12" r="3.4"/>',
  busca: '<circle cx="11" cy="11" r="7"/><path d="M20 20l-3.2-3.2"/>',
  campana: '<path d="M18 8a6 6 0 0 0-12 0c0 7-3 8-3 8h18s-3-1-3-8"/><path d="M13.7 21a2 2 0 0 1-3.4 0"/>',
  chev: '<path d="M9 6l6 6-6 6"/>',
  chevd: '<path d="M6 9l6 6 6-6"/>',
  burg: '<path d="M3 6h18M3 12h18M3 18h18"/>',
  mas: '<path d="M12 5v14M5 12h14"/>',
  check: '<path d="M5 12l5 5L20 6"/>',
  x: '<path d="M6 6l12 12M18 6L6 18"/>',
  tema: '<circle cx="13.5" cy="6.5" r="2.5"/><circle cx="17.5" cy="12" r="2.5"/><circle cx="8.5" cy="7.5" r="2.5"/><circle cx="6.5" cy="12.5" r="2.5"/><path d="M12 22a10 10 0 1 1 0-20c5 0 8 3 8 6.5 0 2.5-2 3.5-4 3.5h-2a2 2 0 0 0-1 3.7c.6.4 1 1 1 1.8A1.5 1.5 0 0 1 12 22z"/>',
  sol: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5L19 19M19 5l-1.5 1.5M6.5 17.5L5 19"/>',
  luna: '<path d="M20 14.5A8 8 0 0 1 9.5 4 7 7 0 1 0 20 14.5z"/>',
};

/** Icono de trazo del sistema de diseno. Los trazos son constantes propias (no entrada de usuario). */
@Component({
  selector: 'g360-icono',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" [innerHTML]="trazos()"></svg>`,
  styles: `:host{display:contents}`,
})
export class IconoComponent {
  readonly nombre = input.required<string>();
  private readonly san = inject(DomSanitizer);
  protected readonly trazos = computed(() =>
    this.san.bypassSecurityTrustHtml(ICONOS[this.nombre()] ?? ''),
  );
}
