import { Component, inject, signal } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ThemeService } from './core/services/theme.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App {
  protected readonly title = signal('erp-frontend');

  constructor() {
    // Eagerly instantiate so a stored theme is applied before the first page
    // renders (index.html also pre-applies it to avoid a flash).
    inject(ThemeService);
  }
}
