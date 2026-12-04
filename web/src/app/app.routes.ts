import { Routes } from '@angular/router';
import { Landing } from './landing/landing';

export const routes: Routes = [
  { path: '', component: Landing, title: 'Planning Poker' },
  {
    path: 'r/:code',
    loadComponent: () => import('./room/room').then((m) => m.RoomPage),
    title: 'Room · Planning Poker',
  },
  { path: '**', redirectTo: '' },
];
