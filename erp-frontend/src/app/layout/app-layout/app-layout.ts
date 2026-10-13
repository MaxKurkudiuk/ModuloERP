import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { UiToasts } from '../../shared/components/ui-toasts/ui-toasts';
import { Header } from '../header/header';
import { Sidebar } from '../sidebar/sidebar';

@Component({
  selector: 'app-app-layout',
  imports: [RouterOutlet, Sidebar, Header, UiToasts],
  templateUrl: './app-layout.html',
  styleUrl: './app-layout.css',
})
export class AppLayout {}
