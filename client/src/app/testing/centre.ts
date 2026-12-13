import { TestBed } from '@angular/core/testing';
import { CentreService } from '../core/centre.service';
import { Feature } from '../core/features';

/** Every feature key: what a centre on the full plan with everything on would see. */
export const allFeatures: string[] = Object.values(Feature);

/** For specs: acts as if this domain's centre has loaded with these features on. */
export function useCentre(features: string[] = allFeatures): void {
  TestBed.inject(CentreService).centre.set({
    slug: 'alnoor',
    name: 'سنتر النور',
    currency: 'EGP',
    primaryHostName: null,
    features,
  });
}

/** For specs: acts as if this is the platform administration site. */
export function usePlatform(): void {
  TestBed.inject(CentreService).isPlatform.set(true);
}
