import { DOCUMENT } from '@angular/common';
import { Component, OnInit, effect, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterOutlet } from '@angular/router';
import { applyBranding } from './core/branding';
import { CentreLookup, CentreService } from './core/centre.service';
import { platformTitle } from './core/site';
import { ThemeService } from './core/theme.service';
import { PlatformBrandingService } from './core/platform-branding.service';
import { Feature } from './core/features';

@Component({
  imports: [RouterOutlet],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App implements OnInit {
  private readonly centres = inject(CentreService);
  private readonly title = inject(Title);
  private readonly platformLook = inject(PlatformBrandingService);

  protected readonly lookup = signal<CentreLookup | null>(null);

  constructor() {
    // The centre's colours, density and tab icon follow the loaded centre (defaults without one).
    // The platform site follows its own look, which no centre shares.
    const doc = inject(DOCUMENT);
    effect(() =>
      applyBranding(
        doc,
        this.centres.isPlatform()
          ? this.platformLook.look()
          : (this.centres.centre()?.branding ?? null),
      ),
    );
    // The designs the platform allows this centre; the platform site opens in its own default.
    const theme = inject(ThemeService);
    effect(() => {
      if (this.centres.isPlatform()) {
        const own = this.platformLook.look()?.themes?.default ?? 'tabler';
        theme.configure({ scope: 'platform', allowed: [own], default: own, switcher: false });
        return;
      }
      const centre = this.centres.centre();
      const choice = centre?.branding?.themes;
      theme.configure({
        scope: centre?.slug ?? null,
        allowed: choice?.allowed ?? [],
        default: choice?.default ?? 'tabler',
        switcher: centre?.features?.includes(Feature.themeSwitcher) ?? false,
      });
    });
  }

  ngOnInit(): void {
    this.centres.current().subscribe((result) => {
      this.lookup.set(result);
      if (result.kind === 'ok') {
        this.title.setTitle(result.centre.name);
      } else if (result.kind === 'platform') {
        this.title.setTitle(platformTitle);
        this.platformLook.refresh();
      }
    });
  }
}
