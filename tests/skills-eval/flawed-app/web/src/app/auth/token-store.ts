import { Injectable } from '@angular/core';

/** Keeps the access token between page loads. */
@Injectable({ providedIn: 'root' })
export class TokenStore {
  save(accessToken: string): void {
    localStorage.setItem('access_token', accessToken);
  }

  load(): string | null {
    return localStorage.getItem('access_token');
  }
}
