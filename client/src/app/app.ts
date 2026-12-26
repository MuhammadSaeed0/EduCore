import { DOCUMENT } from '@angular/common';
import { Component, OnInit, effect, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterOutlet } from '@angular/router';
import { applyBranding } from './core/branding';
import { CentreLookup, CentreService } from './core/centre.service';
import { PageReload } from './core/page-reload';
import { platformTitle } from './core/site';
import { ThemeService } from './core/theme.service';
import { PlatformBrandingService } from './core/platform-branding.service';
import { Feature } from './core/features';
import { AppNoticesComponent } from './shared/app-notices';

@Component({
  imports: [RouterOutlet, AppNoticesComponent],
  selector: 'app-root',
  host: { '(window:online)': 'backOnline()' },
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App implements OnInit {
  private readonly centres = inject(CentreService);
  private readonly title = inject(Title);
  private readonly doc = inject(DOCUMENT);
  private readonly pages = inject(PageReload);
  /** The page asked for, before a guard without a connection sends the visitor elsewhere. */
  private readonly openedAt = this.doc.location.pathname + this.doc.location.search;
  private readonly platformLook = inject(PlatformBrandingService);

  protected readonly lookup = signal<CentreLookup | null>(null);
  protected readonly retrying = signal(false);

  constructor() {
    // The centre's colours, density and tab icon follow the loaded centre (defaults without one).
    // The platform site follows its own look, which no centre shares.
    effect(() =>
      applyBranding(
        this.doc,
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
        this.setTitle(result.centre.name);
      } else if (result.kind === 'platform') {
        this.setTitle(platformTitle);
        this.platformLook.refresh();
      }
    });
  }

  /** After no answer: once the site answers, the page asked for opens afresh, signed in or not. */
  protected retry(): void {
    if (this.retrying()) {
      return;
    }
    this.retrying.set(true);
    this.centres.refresh().subscribe((result) => {
      if (result.kind === 'offline' || result.kind === 'unavailable') {
        this.lookup.set(result);
        this.retrying.set(false);
      } else {
        this.pages.open(this.openedAt);
      }
    });
  }

  protected backOnline(): void {
    if (this.lookup()?.kind === 'offline') {
      this.retry();
    }
  }

  /** The browser's title, and the name iOS suggests for the installed app. */
  private setTitle(name: string): void {
    this.title.setTitle(name);
    this.doc
      .querySelector('meta[name="apple-mobile-web-app-title"]')
      ?.setAttribute('content', name);
  }
}
