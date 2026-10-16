import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';

@Injectable({
  providedIn: 'root',
})
export class ApiService {
  // Backend base URL (ERP.API http launch profile)
  private readonly baseUrl = 'https://localhost:7001/api';

  constructor(private http: HttpClient) {}

  // Optional query skips null/undefined/empty values, the rest go as strings.
  get<T>(
    endpoint: string,
    query?: Record<string, string | number | boolean | null | undefined>,
  ): Observable<T> {
    let params: HttpParams | undefined;
    if (query) {
      params = new HttpParams();
      for (const [key, value] of Object.entries(query)) {
        if (value !== null && value !== undefined && value !== '') {
          params = params.set(key, String(value));
        }
      }
    }
    return this.http.get<T>(`${this.baseUrl}/${endpoint}`, { params });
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
}
