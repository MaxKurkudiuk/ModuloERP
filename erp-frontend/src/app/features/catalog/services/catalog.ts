import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../../core/services/api.service';
import { CatalogItem, CreateItemRequest } from '../models/catalog.models';

@Injectable({
  providedIn: 'root',
})
export class CatalogService {
  private readonly api = inject(ApiService);

  getItems(): Observable<CatalogItem[]> {
    return this.api.get<CatalogItem[]>('items');
  }

  createItem(item: CreateItemRequest): Observable<CatalogItem> {
    return this.api.post<CatalogItem>('items', item);
  }
}
