import { Component, OnInit, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterOutlet } from '@angular/router';
import { CentreLookup, CentreService } from './core/centre.service';
import { platformTitle } from './core/site';

@Component({
  imports: [RouterOutlet],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App implements OnInit {
  private readonly centres = inject(CentreService);
  private readonly title = inject(Title);

  protected readonly lookup = signal<CentreLookup | null>(null);

  ngOnInit(): void {
    this.centres.current().subscribe((result) => {
      this.lookup.set(result);
      if (result.kind === 'ok') {
        this.title.setTitle(result.centre.name);
      } else if (result.kind === 'platform') {
        this.title.setTitle(platformTitle);
      }
    });
  }
}
