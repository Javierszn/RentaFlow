import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth.guard';
import { roleGuard, STAFF } from './core/role.guard';

export const routes: Routes = [
  { path: 'login', title: 'Iniciar sesión · RentaFlow', canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/login').then(m => m.LoginPage) },
  {
    path: '', canActivate: [authGuard],
    loadComponent: () => import('./core/shell').then(m => m.Shell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', title: 'Resumen ejecutivo · RentaFlow', canActivate: [roleGuard], data: { roles: STAFF, label: 'Resumen ejecutivo' },
        loadComponent: () => import('./features/dashboard/dashboard').then(m => m.DashboardPage) },
      { path: 'properties', title: 'Inmuebles · RentaFlow', canActivate: [roleGuard], data: { roles: STAFF, label: 'Inmuebles' },
        loadComponent: () => import('./features/properties/properties').then(m => m.PropertiesPage) },
      { path: 'contracts', title: 'Contratos · RentaFlow', canActivate: [roleGuard], data: { roles: STAFF, label: 'Contratos' },
        loadComponent: () => import('./features/contracts/contracts').then(m => m.ContractsPage) },
      { path: 'billing', title: 'Cobranza · RentaFlow', canActivate: [roleGuard], data: { roles: STAFF, label: 'Cobranza' },
        loadComponent: () => import('./features/billing/billing').then(m => m.BillingPage) },
      { path: 'portal', title: 'Mi portal · RentaFlow', canActivate: [roleGuard], data: { roles: ['Tenant'], label: 'Mi portal' },
        loadComponent: () => import('./features/tenant-portal/portal').then(m => m.PortalPage) },
      { path: 'users', title: 'Usuarios · RentaFlow', canActivate: [roleGuard], data: { roles: ['Admin'], label: 'Usuarios' },
        loadComponent: () => import('./features/users/users').then(m => m.UsersPage) },
      { path: 'audit', title: 'Auditoría · RentaFlow', canActivate: [roleGuard], data: { roles: ['Admin'], label: 'Auditoría' },
        loadComponent: () => import('./features/audit/audit').then(m => m.AuditPage) },
    ],
  },
  { path: '**', redirectTo: '' },
];

