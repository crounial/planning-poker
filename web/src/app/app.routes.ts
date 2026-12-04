import { Routes } from '@angular/router';
import { authGuard } from './auth/auth.guard';
import { Landing } from './landing/landing';

export const routes: Routes = [
  { path: '', component: Landing, canActivate: [authGuard], title: 'Planning Poker' },
  {
    path: 'r/:code',
    canActivate: [authGuard],
    loadComponent: () => import('./room/room').then((m) => m.RoomPage),
    title: 'Room · Planning Poker',
  },
  {
    path: 'login',
    loadComponent: () => import('./login/login').then((m) => m.LoginPage),
    title: 'Sign in · Planning Poker',
  },
  {
    path: 'access-denied',
    loadComponent: () => import('./access-denied/access-denied').then((m) => m.AccessDeniedPage),
    title: 'Access denied · Planning Poker',
  },
  { path: '**', redirectTo: '' },
];
