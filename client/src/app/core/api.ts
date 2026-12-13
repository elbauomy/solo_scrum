import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

/** What every save returns, like the previous version's form actions. */
export interface ActionResult {
  ok?: boolean;
  error?: string;
  message?: string;
  details?: string[];
  [key: string]: unknown;
}

export type Query = Record<string, string | number | boolean | null | undefined | string[]>;

/** Raised for a refused request; the message is shown to the person as it is. */
export class ApiError extends Error {
  constructor(message: string, public status: number, public details?: string[], public body?: unknown) {
    super(message);
  }
}

/** Builds "?a=1&b=2", leaving out empty values (for links and downloads). */
export function toQuery(params: Query): string {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) {
    if (Array.isArray(v)) v.forEach((x) => x && q.append(k, x));
    else if (v !== undefined && v !== null && v !== '' && v !== false) q.set(k, String(v));
  }
  const s = q.toString();
  return s ? `?${s}` : '';
}

/**
 * Talks to the C# API. A 401 means the session ended (or never started): the browser goes to the sign-in page,
 * with the idle message when that was the reason.
 */
@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);
  private router = inject(Router);

  get<T>(path: string, params: Query = {}): Promise<T> {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(params)) {
      if (Array.isArray(v)) v.forEach((x) => (p = p.append(k, x)));
      else if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
    }
    return this.run(this.http.get<T>(`/api/${path}`, { params: p, withCredentials: true }));
  }

  post<T = ActionResult>(path: string, body: unknown = {}): Promise<T> {
    return this.run(this.http.post<T>(`/api/${path}`, body, { withCredentials: true }));
  }

  put<T = ActionResult>(path: string, body: unknown = {}): Promise<T> {
    return this.run(this.http.put<T>(`/api/${path}`, body, { withCredentials: true }));
  }

  delete<T = ActionResult>(path: string, body?: unknown): Promise<T> {
    return this.run(this.http.request<T>('DELETE', `/api/${path}`, { body, withCredentials: true }));
  }

  /** Sends a file (multipart form). */
  upload<T = ActionResult>(path: string, form: FormData): Promise<T> {
    return this.run(this.http.post<T>(`/api/${path}`, form, { withCredentials: true }));
  }

  private async run<T>(req: import('rxjs').Observable<T>): Promise<T> {
    try {
      return await firstValueFrom(req);
    } catch (e) {
      if (e instanceof HttpErrorResponse) {
        const body = (e.error ?? {}) as { error?: string; details?: string[]; reason?: string };
        if (e.status === 401) {
          const idle = body.reason === 'idle';
          if (!this.router.url.startsWith('/login')) void this.router.navigateByUrl(idle ? '/login?ended=idle' : '/login');
          throw new ApiError(body.error ?? 'Please sign in.', 401, undefined, body);
        }
        const message = body.error ?? (e.status === 0 ? 'The server cannot be reached. Check your connection and try again.' : 'Something went wrong. Please try again.');
        throw new ApiError(message, e.status, body.details, body);
      }
      throw e;
    }
  }
}

/** Downloads a file from the API (Excel exports), keeping the server's file name. */
export function download(path: string, params: Query = {}): void {
  const a = document.createElement('a');
  a.href = `/api/${path}${toQuery(params)}`;
  a.download = '';
  document.body.appendChild(a);
  a.click();
  a.remove();
}
