import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';

/**
 * What a signed-in user sees instead of a screen: an address that matches no screen, or a
 * screen whose feature is off for this centre. The address bar keeps what was typed, so the
 * user can see what went wrong and correct it.
 */
@Component({
  selector: 'app-not-found-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <section class="card not-found" aria-labelledby="not-found-title">
      @if (reason() === 'feature') {
        <h1 id="not-found-title">هذه الميزة غير متاحة في خطتك</h1>
        @if (auth.isManager()) {
          <p>يمكنك مراجعة المميزات المتاحة لخطة السنتر وتشغيلها من الإعدادات.</p>
          <p class="actions">
            <a class="button" routerLink="/settings">الإعدادات</a>
            <a routerLink="/">الرئيسية</a>
          </p>
        } @else {
          <p>اطلب من مدير السنتر تشغيلها من الإعدادات.</p>
          <p class="actions"><a class="button" routerLink="/">الرئيسية</a></p>
        }
      } @else {
        <h1 id="not-found-title">الصفحة غير موجودة</h1>
        <p>لا توجد صفحة بهذا العنوان. ربما تغير الرابط أو كُتب بشكل خاطئ.</p>
        <p class="actions"><a class="button" routerLink="/">الرئيسية</a></p>
      }
    </section>
  `,
})
export class NotFoundPage {
  protected readonly auth = inject(AuthService);
  /** From the route's data: "feature" when the screen exists but its feature is off. */
  protected readonly reason = (): 'missing' | 'feature' =>
    this.route.snapshot.data['reason'] === 'feature' ? 'feature' : 'missing';
  private readonly route = inject(ActivatedRoute);
}
