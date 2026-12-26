import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';
import { isPrivateLink } from './app/core/site';

if (isPrivateLink(location.pathname)) {
  // A guardian's report link is a page to read, not an app to install.
  document.querySelector('link[rel="manifest"]')?.remove();
}

bootstrapApplication(App, appConfig).catch((err) => console.error(err));
