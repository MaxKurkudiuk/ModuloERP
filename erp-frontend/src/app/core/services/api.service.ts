import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';

@Injectable({
  providedIn: 'root',
})
export class ApiService {
  // Backend base URL. Runtime config first: the container image rewrites
  // public/config.js from ERP_API_URL at start (Stage 29 Крок 4), and
  // globalThis is window in the browser. Without the runtime global (host
  // dev workflow, specs) the default mirrors the ERP.API http launch profile.
  private readonly baseUrl: string =
    (globalThis as { __ERP_API_URL__?: string }).__ERP_API_URL__ ??
    'https://localhost:7001/api';

  constructor(private http: HttpClient) {}

  // Optional query skips null/undefined/empty values, the rest go as strings.
  get<T>(
    endpoint: string,
    query?: Record<string, string | number | boolean | null | undefined>,
  ): Observable<T> {
    return this.http.get<T>(`${this.baseUrl}/${endpoint}`, {
      params: this.buildParams(query),
    });
  }

  // Binary file download (PDF/XLSX/CSV): same query filtering as get(),
  // but the response body arrives as a Blob instead of parsed JSON.
  download(
    endpoint: string,
    query?: Record<string, string | number | boolean | null | undefined>,
  ): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/${endpoint}`, {
      params: this.buildParams(query),
      responseType: 'blob',
    });
  }

  post<T>(endpoint: string, body: unknown): Observable<T> {
    return this.http.post<T>(`${this.baseUrl}/${endpoint}`, body);
  }

  put<T>(endpoint: string, body: unknown): Observable<T> {
    return this.http.put<T>(`${this.baseUrl}/${endpoint}`, body);
  }

  patch<T>(endpoint: string, body: unknown): Observable<T> {
    return this.http.patch<T>(`${this.baseUrl}/${endpoint}`, body);
  }

  delete<T>(endpoint: string): Observable<T> {
    return this.http.delete<T>(`${this.baseUrl}/${endpoint}`);
  }

  // Shared query builder: skips null/undefined/empty values.
  private buildParams(
    query?: Record<string, string | number | boolean | null | undefined>,
  ): HttpParams | undefined {
    if (!query) {
      return undefined;
    }
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== null && value !== undefined && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return params;
  }
}
