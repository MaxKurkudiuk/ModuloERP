import { ChangeDetectionStrategy, Component } from '@angular/core';

// Stage 20.9 fills this page in: rule table, suggestions and generation.
@Component({
  selector: 'app-reorder-rules',
  templateUrl: './reorder-rules.html',
  styleUrl: './reorder-rules.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReorderRules {}
