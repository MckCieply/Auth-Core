import { Routes } from '@angular/router';
import { InvoicesPage } from './pages/invoices.page';

export const routes: Routes = [
  { path: 'invoices', component: InvoicesPage },
  { path: '', pathMatch: 'full', redirectTo: 'invoices' },
];
