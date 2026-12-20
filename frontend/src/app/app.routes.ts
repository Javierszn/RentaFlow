import { Routes } from '@angular/router';
import { authGuard, expensesEnabledGuard, guestGuard } from './core/auth.guard';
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
      { path: 'reports', title: 'Reportes · RentaFlow', canActivate: [roleGuard], data: { roles: STAFF, label: 'Reportes' },
        loadComponent: () => import('./features/reports/reports').then(m => m.ReportsPage) },
      { path: 'expenses', title: 'Gastos · RentaFlow', canActivate: [roleGuard, expensesEnabledGuard], data: { roles: STAFF, label: 'Gastos' },
        loadComponent: () => import('./features/expenses/expenses').then(m => m.ExpensesPage) },
      { path: 'profile', title: 'Mi perfil · RentaFlow', data: { label: 'Mi perfil' },
        loadComponent: () => import('./features/profile/profile').then(m => m.ProfilePage) },
      { path: 'portal', title: 'Mi portal · RentaFlow', canActivate: [roleGuard], data: { roles: ['Tenant'], label: 'Mi portal' },
        loadComponent: () => import('./features/tenant-portal/portal').then(m => m.PortalPage) },
      { path: 'users', title: 'Usuarios · RentaFlow', canActivate: [roleGuard], data: { roles: ['Admin'], label: 'Usuarios' },
        loadComponent: () => import('./features/users/users').then(m => m.UsersPage) },
      { path: 'audit', title: 'Auditoría · RentaFlow', canActivate: [roleGuard], data: { roles: ['Admin'], label: 'Auditoría' },
        loadComponent: () => import('./features/audit/audit').then(m => m.AuditPage) },
    ],
  },
  { path: '**', title: 'Página no encontrada · RentaFlow',
    loadComponent: () => import('./features/not-found/not-found').then(m => m.NotFoundPage) },
];

