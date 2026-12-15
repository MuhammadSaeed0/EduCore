import { DOCUMENT } from '@angular/common';
import { Component, OnInit, effect, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterOutlet } from '@angular/router';
import { applyBranding } from './core/branding';
import { CentreLookup, CentreService } from './core/centre.service';
import { platformTitle } from './core/site';
import { ThemeService } from './core/theme.service';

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

  constructor() {
    // The centre's colours, density and tab icon follow the loaded centre (defaults without one).
    const doc = inject(DOCUMENT);
    // The chosen look (data-theme on <html>) is set as soon as the app starts.
    inject(ThemeService);
    effect(() => applyBranding(doc, this.centres.centre()?.branding ?? null));
  }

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
