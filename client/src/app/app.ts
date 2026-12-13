import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { HealthService } from './core/health.service';

type ConnectionState = 'checking' | 'ok' | 'degraded' | 'offline';

@Component({
  imports: [RouterOutlet],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App implements OnInit {
  private readonly health = inject(HealthService);

  protected readonly state = signal<ConnectionState>('checking');

  ngOnInit(): void {
    this.health.check().subscribe({
      next: (result) => this.state.set(result.status === 'ok' ? 'ok' : 'degraded'),
      error: () => this.state.set('offline'),
    });
  }
}
