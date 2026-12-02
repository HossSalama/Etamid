import { Component, OnDestroy, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { DealsService, BankAccount } from '../../core/services/deals.service';
import { LanguageService } from '../../core/services/language.service';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

// حسابي — the design's profile page (profile verified / not verified.png),
// adapted for web: same content, centered column, two cards side by side
// on desktop. The old profile tab inside home is gone: عناويني and
// بيانات المتجر were removed from this page, and the bank account moved
// here from the home sidebar.
@Component({
  selector: 'app-profile-page',
  standalone: true,
  imports: [RouterLink, BottomNavComponent],
  template: `
    <div class="profile-page" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'">
      <h1 class="page-title">{{ lang.t('profile_page_title') }}</h1>

      <!-- Hero: black card with avatar, name, email, Nafath badge -->
      <section class="hero-card">
        <div class="hero-main">
          <div class="hero-avatar">
            @if (auth.currentUser()?.avatarUrl) {
              <img [src]="auth.currentUser()!.avatarUrl" [alt]="lang.t('profile_photo')" />
            } @else {
              <span>{{ auth.currentUser()?.name?.charAt(0) || '👤' }}</span>
            }
            @if (auth.currentUser()?.nafathVerified) {
              <span class="hero-verified-check" aria-hidden="true">✓</span>
            }
          </div>
          <div class="hero-info">
            <h2>{{ auth.currentUser()?.name }}</h2>
            <p dir="ltr">{{ auth.currentUser()?.email }}</p>
            @if (auth.currentUser()?.nafathVerified) {
              <span class="nafath-badge verified">{{ lang.t('home_nafath_verified') }}</span>
            } @else {
              <span class="nafath-badge unverified">{{ lang.t('home_nafath_unverified') }}</span>
            }
          </div>
        </div>
        <a routerLink="/profile/edit" class="hero-link">{{ lang.t('profile_edit_profile_link') }} ‹</a>
      </section>

      <!-- Nafath: only while the identity is NOT verified -->
      @if (!auth.currentUser()?.nafathVerified) {
        <section class="nafath-banner">
          <div class="nafath-head">
            <span class="nafath-icon" aria-hidden="true">🛡️</span>
            <h3>{{ lang.t('profile_nafath_title') }}</h3>
            <span class="nafath-optional">{{ lang.t('profile_nafath_optional') }}</span>
          </div>
          <p>{{ lang.t('profile_nafath_desc') }}</p>
          @if (nafathError()) {
            <p class="nafath-message nafath-error" role="alert">{{ lang.t('profile_nafath_error') }}</p>
          }
          @if (nafathVerifiedMsg()) {
            <p class="nafath-message nafath-success" role="status">{{ lang.t('profile_nafath_verified') }}</p>
          } @else if (nafathRequest(); as req) {
            <div class="nafath-pending">
              <p class="nafath-waiting">{{ lang.t('profile_nafath_waiting') }}</p>
              <p class="nafath-number" dir="ltr">{{ req.randomNumber }}</p>
              <p class="nafath-hint">{{ lang.t('profile_nafath_number_hint') }}</p>
              @if (nafathExpired()) {
                <p class="nafath-message nafath-error" role="alert">{{ lang.t('profile_nafath_expired') }}</p>
                <button type="button" class="btn btn-black" (click)="startNafath()">
                  {{ lang.t('profile_nafath_retry') }}
                </button>
              } @else {
                <p class="nafath-countdown">{{ lang.t('profile_nafath_expires') }} {{ remainingSeconds() }}s</p>
                <button type="button" class="btn btn-outline-coral" (click)="cancelNafath()">
                  {{ lang.t('profile_nafath_cancel') }}
                </button>
              }
            </div>
          } @else {
            <button type="button" class="btn-nafath" (click)="startNafath()" [disabled]="isStartingNafath()">
              {{ lang.t('profile_nafath_action') }} ‹
            </button>
          }
        </section>
      }

      <div class="profile-grid">
        <!-- Bank account (moved here from the home sidebar) -->
        <section class="profile-card">
          <h3 class="card-title"><span aria-hidden="true">🏦</span> {{ lang.t('bank_title') }}</h3>
          @if (isLoadingBank()) {
            <p class="card-note">{{ lang.t('profile_loading') }}</p>
          } @else if (bankAccount(); as bank) {
            <div class="bank-view">
              <div class="bank-info">
                <p class="bank-holder">{{ bank.holderName }}</p>
                <p class="bank-iban" dir="ltr">{{ bank.ibanMasked }}</p>
              </div>
              @if (bank.bankLogoUrl) {
                <img class="bank-logo" [src]="bank.bankLogoUrl" [alt]="bank.bankName" />
              } @else {
                <span class="bank-name">{{ bank.bankName }}</span>
              }
            </div>
            <a routerLink="/profile/bank-account" class="card-link">{{ lang.t('profile_bank_edit_link') }} ‹</a>
          } @else {
            <p class="card-note">{{ lang.t('bank_empty') }}</p>
            <a routerLink="/profile/bank-account" class="btn btn-black">{{ lang.t('profile_bank_add') }}</a>
          }
        </section>

        <!-- Help and support -->
        <section class="profile-card">
          <h3 class="card-title"><span aria-hidden="true">🎧</span> {{ lang.t('profile_help_title') }}</h3>
          <nav class="link-list">
            <a routerLink="/faq" class="link-row">
              <span class="link-text">
                <strong>{{ lang.t('profile_faq_title') }}</strong>
                <small>{{ lang.t('profile_faq_desc') }}</small>
              </span>
              <span class="link-chevron" aria-hidden="true">‹</span>
            </a>
            <a routerLink="/support/contact" class="link-row">
              <span class="link-text">
                <strong>{{ lang.t('profile_contact_title') }}</strong>
                <small>{{ lang.t('profile_contact_desc') }}</small>
              </span>
              <span class="link-chevron" aria-hidden="true">‹</span>
            </a>
            <a routerLink="/support/requests" class="link-row">
              <span class="link-text">
                <strong>{{ lang.t('profile_requests_title') }}</strong>
                <small>{{ lang.t('profile_requests_desc') }}</small>
              </span>
              <span class="link-chevron" aria-hidden="true">‹</span>
            </a>
          </nav>
        </section>
      </div>

      <!-- Account settings -->
      <section class="profile-card">
        <h3 class="card-title"><span aria-hidden="true">⚙️</span> {{ lang.t('profile_settings_title') }}</h3>
        <nav class="link-list">
          <a routerLink="/privacy" class="link-row">
            <span class="link-text"><strong>{{ lang.t('profile_security_title') }}</strong></span>
            <span class="link-chevron" aria-hidden="true">‹</span>
          </a>
          <a routerLink="/terms" class="link-row">
            <span class="link-text"><strong>{{ lang.t('profile_terms_title') }}</strong></span>
            <span class="link-chevron" aria-hidden="true">‹</span>
          </a>
          <a routerLink="/addresses" class="link-row">
            <span class="link-text"><strong>{{ lang.t('addresses_title') }}</strong></span>
            <span class="link-chevron" aria-hidden="true">‹</span>
          </a>
        </nav>
      </section>

      <button type="button" class="logout-btn" (click)="logout()">
        {{ lang.t('profile_logout') }}
      </button>

      <app-bottom-nav activeNav="profile" />
    </div>
  `,
  styles: [`
    :host {
      display: block;
      background-color: #f8f9fa;
      min-height: 100vh;
      font-family: 'Cairo', system-ui, -apple-system, sans-serif;
    }

    .profile-page {
      max-width: 880px;
      margin: 0 auto;
      padding: 1.25rem 1rem 7rem;
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }

    .page-title {
      font-size: 1.5rem;
      font-weight: 850;
      color: #eb5757;
      margin: 0.25rem 0 0.5rem;
      text-align: center;
    }

    /* Hero: black card, like the design */
    .hero-card {
      background: #111827;
      color: #fff;
      border-radius: 20px;
      padding: 1.5rem;
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }

    .hero-main {
      display: flex;
      align-items: center;
      gap: 1rem;
    }

    .hero-avatar {
      position: relative;
      width: 76px;
      height: 76px;
      flex-shrink: 0;
      border-radius: 16px;
      overflow: visible;
      background: #ffe4e6;
      color: #111827;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 2rem;
      font-weight: 800;
      border: 2px solid #eb5757;
    }

    .hero-avatar img {
      width: 100%;
      height: 100%;
      object-fit: cover;
      border-radius: 14px;
      display: block;
    }

    .hero-verified-check {
      position: absolute;
      bottom: -6px;
      inset-inline-start: -6px;
      width: 26px;
      height: 26px;
      border-radius: 50%;
      background: #22c55e;
      color: #fff;
      font-size: 0.85rem;
      display: flex;
      align-items: center;
      justify-content: center;
      border: 2px solid #111827;
    }

    .hero-info {
      min-width: 0;
      display: flex;
      flex-direction: column;
      gap: 0.25rem;
    }

    .hero-info h2 {
      margin: 0;
      font-size: 1.25rem;
      font-weight: 850;
      color: #f87171;
    }

    .hero-info p {
      margin: 0;
      color: #d1d5db;
      font-size: 0.9rem;
      overflow-wrap: anywhere;
    }

    .nafath-badge {
      align-self: flex-start;
      margin-top: 0.35rem;
      padding: 0.3rem 0.8rem;
      border-radius: 999px;
      font-size: 0.8rem;
      font-weight: 800;
      white-space: nowrap;
    }

    .nafath-badge.verified {
      background: #dcfce7;
      color: #15803d;
    }

    .nafath-badge.unverified {
      background: #e5e7eb;
      color: #4b5563;
    }

    .hero-link {
      color: #eb5757;
      font-weight: 800;
      text-decoration: none;
      align-self: flex-start;
    }

    .hero-link:hover {
      text-decoration: underline;
    }

    /* Nafath banner (not verified only) */
    .nafath-banner {
      background: #ecfdf5;
      border: 1px solid #bbf7d0;
      border-radius: 20px;
      padding: 1.25rem 1.5rem;
      display: flex;
      flex-direction: column;
      gap: 0.6rem;
    }

    .nafath-head {
      display: flex;
      align-items: center;
      gap: 0.6rem;
    }

    .nafath-icon {
      font-size: 1.4rem;
    }

    .nafath-head h3 {
      margin: 0;
      font-size: 1.05rem;
      font-weight: 850;
      color: #065f46;
    }

    .nafath-optional {
      font-size: 0.75rem;
      font-weight: 800;
      color: #059669;
      background: #d1fae5;
      border-radius: 999px;
      padding: 0.2rem 0.6rem;
    }

    .nafath-banner p {
      margin: 0;
      color: #374151;
      line-height: 1.8;
    }

    .btn-nafath {
      align-self: flex-start;
      padding: 0.6rem 1.25rem;
      border: 1px solid #059669;
      border-radius: 999px;
      background: #fff;
      color: #047857;
      font: inherit;
      font-weight: 800;
      cursor: pointer;
    }

    .btn-nafath:disabled {
      opacity: 0.55;
      cursor: not-allowed;
    }

    .nafath-pending {
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
      align-items: flex-start;
    }

    .nafath-waiting {
      font-weight: 800;
      color: #065f46;
    }

    .nafath-number {
      font-size: 2rem;
      font-weight: 900;
      letter-spacing: 0.35rem;
      color: #111827;
      background: #fff;
      border: 1px solid #bbf7d0;
      border-radius: 12px;
      padding: 0.4rem 1rem;
    }

    .nafath-hint {
      font-size: 0.85rem;
      color: #6b7280;
    }

    .nafath-countdown {
      font-weight: 800;
      color: #b45309;
    }

    .nafath-message {
      font-weight: 800;
    }

    .nafath-error {
      color: #991b1b;
    }

    .nafath-success {
      color: #065f46;
    }

    /* Two cards side by side on desktop, stacked on mobile */
    .profile-grid {
      display: grid;
      gap: 1rem;
    }

    @media (min-width: 768px) {
      .profile-grid {
        grid-template-columns: 1fr 1fr;
      }
    }

    .profile-card {
      background: #fff;
      border: 1px solid #f1f5f9;
      border-radius: 20px;
      padding: 1.25rem 1.5rem;
      box-shadow: 0 4px 18px rgba(17, 24, 39, 0.03);
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
    }

    .card-title {
      margin: 0;
      font-size: 1.1rem;
      font-weight: 850;
      color: #111827;
      display: flex;
      align-items: center;
      gap: 0.5rem;
    }

    .card-note {
      margin: 0;
      color: #6b7280;
      line-height: 1.8;
    }

    .card-link {
      color: #eb5757;
      font-weight: 800;
      text-decoration: none;
      align-self: flex-start;
    }

    .card-link:hover {
      text-decoration: underline;
    }

    .bank-view {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 1rem;
    }

    .bank-info {
      display: flex;
      flex-direction: column;
      gap: 0.25rem;
      min-width: 0;
    }

    .bank-holder {
      margin: 0;
      font-weight: 800;
      color: #111827;
    }

    .bank-iban {
      margin: 0;
      color: #6b7280;
      font-size: 0.95rem;
    }

    .bank-logo {
      max-width: 120px;
      max-height: 48px;
      object-fit: contain;
      flex-shrink: 0;
    }

    .bank-name {
      font-weight: 800;
      color: #374151;
      flex-shrink: 0;
    }

    .link-list {
      display: flex;
      flex-direction: column;
    }

    .link-row {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 1rem;
      padding: 0.85rem 0;
      text-decoration: none;
      color: inherit;
      border-top: 1px solid #f1f5f9;
    }

    .link-row:first-child {
      border-top: 0;
      padding-top: 0.25rem;
    }

    .link-text {
      display: flex;
      flex-direction: column;
      gap: 0.15rem;
      min-width: 0;
    }

    .link-text strong {
      color: #eb5757;
      font-weight: 800;
    }

    .link-text small {
      color: #6b7280;
      font-size: 0.82rem;
      font-weight: 400;
    }

    .link-chevron {
      color: #eb5757;
      font-weight: 800;
      font-size: 1.2rem;
      flex-shrink: 0;
    }

    .logout-btn {
      width: 100%;
      padding: 0.9rem 1.5rem;
      border: 2px solid #eb5757;
      border-radius: 999px;
      background: #fff;
      color: #eb5757;
      font: inherit;
      font-size: 1.05rem;
      font-weight: 850;
      cursor: pointer;
    }

    .logout-btn:hover {
      background: #fef2f2;
    }

    .btn {
      padding: 0.7rem 1.25rem;
      border-radius: 999px;
      font: inherit;
      font-weight: 800;
      cursor: pointer;
    }

    .btn-black {
      border: 0;
      background: #111827;
      color: #fff;
      align-self: flex-start;
    }

    .btn-outline-coral {
      border: 1px solid #eb5757;
      background: #fff;
      color: #eb5757;
    }
  `],
})
export class ProfilePageComponent implements OnDestroy {
  protected readonly lang = inject(LanguageService);
  protected readonly auth = inject(AuthService);
  private readonly dealsApi = inject(DealsService);
  private readonly router = inject(Router);

  protected readonly bankAccount = signal<BankAccount | null>(null);
  protected readonly isLoadingBank = signal(true);

  // Nafath verification flow (POST /me/kyc/nafath/start, then poll status).
  // NOTE: the backend still uses the FakeNafathClient in development — a
  // request is auto-approved a few seconds after it starts. The real
  // integration needs Elm onboarding and replaces that client; this page
  // only drives the endpoints that already exist.
  protected readonly isStartingNafath = signal(false);
  protected readonly nafathError = signal(false);
  protected readonly nafathVerifiedMsg = signal(false);
  protected readonly nafathExpired = signal(false);
  protected readonly nafathRequest = signal<{ requestId: string; randomNumber: string; expiresAt: number } | null>(null);
  protected readonly remainingSeconds = signal(0);
  private nafathTimer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    this.dealsApi.getMyBankAccount().subscribe({
      next: (res) => {
        this.isLoadingBank.set(false);
        if (res.success) this.bankAccount.set(res.data ?? null);
      },
      error: () => this.isLoadingBank.set(false),
    });
  }

  ngOnDestroy(): void {
    this.stopNafathTimer();
  }

  protected logout(): void {
    this.auth.logout();
    void this.router.navigate(['/auth/welcome']);
  }

  protected startNafath(): void {
    if (this.isStartingNafath()) return;
    this.isStartingNafath.set(true);
    this.nafathError.set(false);
    this.nafathExpired.set(false);
    this.nafathVerifiedMsg.set(false);
    this.auth.startNafath().subscribe({
      next: (res) => {
        this.isStartingNafath.set(false);
        if (!res.success || !res.data) {
          this.nafathError.set(true);
          return;
        }
        const expiresAt = Date.now() + res.data.expiresInSeconds * 1000;
        this.nafathRequest.set({ requestId: res.data.requestId, randomNumber: res.data.randomNumber, expiresAt });
        this.remainingSeconds.set(res.data.expiresInSeconds);
        this.startNafathTimer();
      },
      error: () => {
        this.isStartingNafath.set(false);
        this.nafathError.set(true);
      },
    });
  }

  protected cancelNafath(): void {
    this.stopNafathTimer();
    this.nafathRequest.set(null);
  }

  private startNafathTimer(): void {
    this.stopNafathTimer();
    this.nafathTimer = setInterval(() => {
      const req = this.nafathRequest();
      if (!req) return this.stopNafathTimer();
      const remaining = Math.max(0, Math.ceil((req.expiresAt - Date.now()) / 1000));
      this.remainingSeconds.set(remaining);
      if (remaining <= 0) {
        this.stopNafathTimer();
        this.nafathExpired.set(true);
        return;
      }
      this.auth.getNafathStatus(req.requestId).subscribe({
        next: (res) => {
          if (!res.success || !res.data) return;
          if (res.data.status === 'Verified') {
            this.stopNafathTimer();
            this.nafathRequest.set(null);
            this.nafathVerifiedMsg.set(true);
            this.auth.refreshProfile().subscribe({ error: () => {} });
          } else if (res.data.status === 'Expired' || res.data.status === 'Rejected') {
            this.stopNafathTimer();
            this.nafathExpired.set(true);
          }
        },
        error: () => {},
      });
    }, 2000);
  }

  private stopNafathTimer(): void {
    if (this.nafathTimer !== null) {
      clearInterval(this.nafathTimer);
      this.nafathTimer = null;
    }
  }
}
