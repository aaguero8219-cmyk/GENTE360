import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '@env/environment';

/** Cliente HTTP fino sobre el backend (environment.apiBase). */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  get<T>(ruta: string): Promise<T> {
    return firstValueFrom(this.http.get<T>(environment.apiBase + ruta));
  }

  post<T>(ruta: string, cuerpo: unknown, headers?: Record<string, string>): Promise<T> {
    return firstValueFrom(this.http.post<T>(environment.apiBase + ruta, cuerpo, headers ? { headers } : undefined));
  }

  put<T>(ruta: string, cuerpo: unknown): Promise<T> {
    return firstValueFrom(this.http.put<T>(environment.apiBase + ruta, cuerpo));
  }

  delete<T = void>(ruta: string, cuerpo?: unknown): Promise<T> {
    return firstValueFrom(this.http.delete<T>(environment.apiBase + ruta, cuerpo === undefined ? undefined : { body: cuerpo }));
  }

  /** Descarga un archivo (blob) autenticado: el token lo pone el authInterceptor. */
  async descargar(ruta: string, archivo: string): Promise<void> {
    const blob = await firstValueFrom(this.http.get(environment.apiBase + ruta, { responseType: 'blob' }));
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = archivo;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  }
}
