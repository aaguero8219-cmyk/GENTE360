import { Directive, ElementRef, OnDestroy, OnInit, inject } from '@angular/core';

/** Foco de un modal: al abrir pasa al primer control del dialogo (asi funciona Escape) y al cerrar vuelve al elemento que lo abrio. */
@Directive({ selector: '[g360ModalFoco]' })
export class ModalFocoDirective implements OnInit, OnDestroy {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private origen: HTMLElement | null = null;

  ngOnInit(): void {
    this.origen = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const caja = this.host.querySelector<HTMLElement>('[role="dialog"]') ?? this.host;
    const primero = caja.querySelector<HTMLElement>('input:not([disabled]), select:not([disabled]), textarea:not([disabled]), button:not([disabled])');
    if (primero) primero.focus();
    else { caja.tabIndex = -1; caja.focus(); }
  }

  ngOnDestroy(): void {
    if (this.origen?.isConnected) this.origen.focus();
  }
}
