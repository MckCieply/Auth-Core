import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';

interface Invoice {
  id: number;
  number: string;
  amount_cents: number;
}

@Component({
  selector: 'app-invoices',
  template: `
    <h1>Invoices</h1>
    <ul>
      @for (invoice of invoices(); track invoice.id) {
        <li>{{ invoice.number }}: {{ invoice.amount_cents / 100 }}</li>
      }
    </ul>
  `,
})
export class InvoicesPage {
  private readonly http = inject(HttpClient);
  readonly invoices = signal<Invoice[]>([]);

  constructor() {
    this.http.get<Invoice[]>('/api/v1/invoices').subscribe((rows) => this.invoices.set(rows));
  }
}
