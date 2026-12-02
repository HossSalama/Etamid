import { Component, EventEmitter, Input, Output, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../services/auth.service';
import { LanguageService } from '../../services/language.service';

export type NavTab = 'home' | 'deals' | 'shop' | 'company' | 'wallet' | 'profile';

@Component({
  selector: 'app-bottom-nav',
  standalone: true,
  template: `
    <nav class="bottom-nav-bar" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'" aria-label="Main Navigation">
      <button
        type="button"
        class="nav-item"
        [class.active]="activeNav === 'home'"
        (click)="onSelect('home')"
        [attr.aria-current]="activeNav === 'home' ? 'page' : null"
      >
        <span class="nav-icon" aria-hidden="true">🏠</span>
        <span class="nav-label">{{ lang.t('home_nav_home') }}</span>
      </button>

      <button
        type="button"
        class="nav-item"
        [class.active]="activeNav === 'deals'"
        (click)="onSelect('deals')"
        [attr.aria-current]="activeNav === 'deals' ? 'page' : null"
      >
        <span class="nav-icon" aria-hidden="true">📑</span>
        <span class="nav-label">{{ lang.t('home_nav_deals') }}</span>
      </button>

      <button
        type="button"
        class="nav-item"
        [class.active]="activeNav === 'profile'"
        (click)="onSelect('profile')"
        [attr.aria-current]="activeNav === 'profile' ? 'page' : null"
      >
        <span class="nav-icon" aria-hidden="true">
          @if (authService.currentUser()?.avatarUrl) {
            <img
              class="nav-avatar-img"
              [src]="authService.currentUser()?.avatarUrl"
              [alt]="lang.t('profile_photo')"
            />
          } @else {
            👤
          }
        </span>
        <span class="nav-label">{{ lang.t('home_nav_profile') }}</span>
      </button>

      <button
        type="button"
        class="nav-item"
        [class.active]="activeNav === 'wallet'"
        (click)="onSelect('wallet')"
        [attr.aria-current]="activeNav === 'wallet' ? 'page' : null"
      >
        <span class="nav-icon" aria-hidden="true">💳</span>
        <span class="nav-label">{{ lang.t('home_nav_wallet') }}</span>
      </button>

      @if (isCompany()) {
        <button
          type="button"
          class="nav-item"
          [class.active]="activeNav === 'company'"
          (click)="onSelect('company')"
          [attr.aria-current]="activeNav === 'company' ? 'page' : null"
        >
          <span class="nav-icon" aria-hidden="true">🏢</span>
          <span class="nav-label">{{ lang.t('company_nav') }}</span>
        </button>
      }
    </nav>
  `,
})
export class BottomNavComponent {
  // No default tab: a page that passes no activeNav highlights nothing
  // (e.g. notifications). Pages pass their own tab explicitly.
  @Input() activeNav: NavTab | null = null;
  @Output() readonly navChange = new EventEmitter<NavTab>();

  protected readonly lang = inject(LanguageService);
  protected readonly authService = inject(AuthService);
  private readonly router = inject(Router);

  protected isCompany(): boolean {
    return this.authService.currentUser()?.type === 'company';
  }

  onSelect(tab: NavTab): void {
    if (tab === 'shop') {
      void this.router.navigate(['/shop']);
      return;
    }
    // حسابي is its own page now (/profile), not a tab inside home.
    if (tab === 'profile') {
      void this.router.navigate(['/profile']);
      return;
    }
    // The wallet is its own page (/wallet) for everyone.
    if (tab === 'wallet') {
      void this.router.navigate(['/wallet']);
      return;
    }
    // شركات is its own page (/company-deals) for company accounts.
    if (tab === 'company') {
      void this.router.navigate(['/company-deals']);
      return;
    }
    // صفقاتي is company-aware: for company accounts the individual
    // deals section is hidden on home, so go to /company-deals instead
    // of scrolling to a section that is not there.
    if (tab === 'deals' && this.isCompany()) {
      void this.router.navigate(['/company-deals']);
      return;
    }

    // Tabs that live on the dashboard: home, deals
    const currentUrl = this.router.url.split('?')[0];
    if (currentUrl === '/home' || currentUrl === '/') {
      this.navChange.emit(tab);
    } else {
      void this.router.navigate(['/home'], { queryParams: { tab } });
    }
  }
}
