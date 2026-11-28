import { Routes } from '@angular/router';
import { authGuard } from '@core/auth/auth.guard';
import { ShellComponent } from '@shared/layout/shell';
import { LoginComponent } from '@features/auth/login';
import { MfaComponent } from '@features/auth/mfa';

export const rutas: Routes = [
  { path: 'login', component: LoginComponent },
  { path: 'mfa', component: MfaComponent },
  // Rutas protegidas bajo el cascaron; los modulos siguientes cuelgan de aqui.
  { path: '', component: ShellComponent, canActivate: [authGuard], children: [] },
  { path: '**', redirectTo: '' },
];
