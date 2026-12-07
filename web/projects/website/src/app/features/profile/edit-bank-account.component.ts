import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { DealsService, BankAccount, LookupItem } from '../../core/services/deals.service';
import { LanguageService } from '../../core/services/language.service';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

// تعديل الحساب البنكي — the design's Edit Bank Account page
// (Edit Bank Account.png), adapted for web: centered form column.
// The bank list comes from GET /api/v1/lookups/banks (already exists);
// the bank is optional — without it the backend derives the bank from
// the IBAN (digits 5-6), as before. The IBAN field always starts empty:
// the API only returns the masked IBAN, so the full number must be
// re-entered to save (same as the old home form).
@Component({
  selector: 'app-edit-bank-account',
  standalone: true,
  imports: [BottomNavComponent],
  template: `
    <div class="edit-page" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'">
      <header class="page-head">
        <button type="button" class="back-btn" (click)="goBack()" [attr.aria-label]="lang.t('back')">‹</button>
        <h1 class="page-title">{{ lang.t('profile_bank_edit_title') }}</h1>
        <span class="head-spacer"></span>
      </header>

      <!-- Current bank account, like the design's top card -->
      @if (isLoading()) {
        <p class="page-note">{{ lang.t('profile_loading') }}</p>
      } @else if (bankAccount(); as bank) {
        <section class="profile-card">
          <h3 class="card-title"><span aria-hidden="true">🏦</span> {{ lang.t('bank_title') }}</h3>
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
        </section>
      }

      <form class="edit-form" (submit)="onSubmit($event)" novalidate>
        <label class="form-field">
          <span>{{ lang.t('bank_bank_label') }}</span>
          @if (isLoadingBanks()) {
            <p class="page-note">{{ lang.t('profile_bank_loading') }}</p>
          }
          <select
            [value]="selectedBankId() ?? ''"
            (change)="selectedBankId.set($any($event.target).value ? +$any($event.target).value : null)"
          >
            <option value="">{{ lang.t('profile_bank_select') }}</option>
            @for (bank of banks(); track bank.id) {
              <option [value]="bank.id">{{ bank.name }}</option>
            }
          </select>
        </label>

        <label class="form-field">
          <span>{{ lang.t('bank_holder_label') }}</span>
          <input
            type="text"
            [value]="holderName()"
            (input)="holderName.set($any($event.target).value)"
            [placeholder]="lang.t('bank_holder_placeholder')"
            maxlength="150"
          />
        </label>

        <div class="form-field">
          <span>{{ lang.t('bank_iban_label') }}</span>
          <div class="iban-field-box">
            <input
              type="text"
              dir="ltr"
              [value]="iban()"
              (input)="iban.set($any($event.target).value)"
              [placeholder]="bankAccount()?.ibanMasked ?? lang.t('bank_iban_placeholder')"
              maxlength="29"
            />
            <p class="iban-hint" role="note">⚠️ {{ lang.t('profile_bank_iban_hint') }}</p>
          </div>
          @if (bankAccount()) {
            <small class="field-hint">{{ lang.t('bank_iban_again_hint') }}</small>
          }
        </div>

        @if (bankError()) {
          <p class="form-message form-error" role="alert">{{ lang.t(bankError()!) }}</p>
        }
        @if (bankSaved()) {
          <p class="form-message form-success" role="status">{{ lang.t('bank_saved') }}</p>
        }

        <button type="submit" class="btn btn-black btn-wide" [disabled]="isSaving()">
          {{ isSaving() ? lang.t('profile_saving') : lang.t('profile_save') }}
        </button>
        <button type="button" class="back-link" (click)="goBack()">{{ lang.t('profile_page_title') }} ‹</button>
      </form>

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

    .edit-page {
      max-width: 720px;
      margin: 0 auto;
      padding: 1.25rem 1rem 7rem;
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 1.25rem;
    }

    .page-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
    }

    .back-btn {
      background: none;
      border: none;
      cursor: pointer;
      color: #eb5757;
      font-family: inherit;
      font-size: 1.8rem;
      font-weight: 800;
      text-decoration: none;
      line-height: 1;
      padding: 0.25rem 0.5rem;
    }

    .page-title {
      font-size: 1.5rem;
      font-weight: 850;
      color: #eb5757;
      margin: 0;
      text-align: center;
      flex: 1;
    }

    .head-spacer {
      width: 40px;
    }

    .page-note {
      margin: 0;
      color: #6b7280;
      line-height: 1.8;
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

    .edit-form {
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }

    .form-field {
      display: flex;
      flex-direction: column;
      gap: 0.4rem;
      font-weight: 800;
      color: #111827;
    }

    .form-field input,
    .form-field select {
      width: 100%;
      padding: 0.8rem 1rem;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      font: inherit;
      font-weight: 400;
      background: #fff;
      box-sizing: border-box;
    }

    .iban-field-box {
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      overflow: hidden;
      background: #fff;
    }

    .iban-field-box input {
      border: 0;
      border-bottom: 1px solid #fef9c3;
      border-radius: 12px 12px 0 0;
    }

    .iban-field-box input:focus {
      outline: none;
      border-bottom-color: #fde68a;
    }

    .iban-hint {
      margin: 0;
      padding: 0.6rem 1rem;
      border-radius: 0 0 12px 12px;
      background: #fef9c3;
      color: #854d0e;
      font-weight: 800;
      font-size: 0.85rem;
    }

    .field-hint {
      color: #6b7280;
      font-weight: 400;
      font-size: 0.85rem;
    }

    .form-message {
      margin: 0;
      padding: 0.75rem 1rem;
      border-radius: 12px;
      font-weight: 800;
      line-height: 1.7;
    }

    .form-error {
      background: #fef2f2;
      color: #991b1b;
    }

    .form-success {
      background: #ecfdf5;
      color: #065f46;
    }

    .btn {
      padding: 0.85rem 1.5rem;
      border-radius: 999px;
      font: inherit;
      font-weight: 800;
      cursor: pointer;
    }

    .btn:disabled {
      opacity: 0.55;
      cursor: not-allowed;
    }

    .btn-black {
      border: 0;
      background: #111827;
      color: #fff;
    }

    .btn-wide {
      width: 100%;
      font-size: 1.05rem;
    }

    .back-link {
      background: none;
      border: none;
      font: inherit;
      cursor: pointer;
      padding: 0;
      color: #eb5757;
      font-weight: 800;
      text-decoration: none;
      align-self: center;
    }

    .back-link:hover {
      text-decoration: underline;
    }
  `],
})
export class EditBankAccountComponent {
  protected readonly lang = inject(LanguageService);
  private readonly dealsApi = inject(DealsService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  /**
   * Where to go after the account is saved. The accept-deal flow passes
   * ?returnTo=/deals/:id/accept?autoAccept=1 so the deal is accepted by
   * itself as soon as the account exists. Plain /profile otherwise.
   * Only in-app paths are honoured (must start with '/').
   */
  private readonly returnTo: string | null = this.route.snapshot.queryParamMap.get('returnTo');

  protected readonly bankAccount = signal<BankAccount | null>(null);
  protected readonly banks = signal<LookupItem[]>([]);
  protected readonly isLoading = signal(true);
  protected readonly isLoadingBanks = signal(true);

  protected readonly holderName = signal('');
  protected readonly iban = signal('');
  protected readonly selectedBankId = signal<number | null>(null);
  protected readonly bankError = signal<string | null>(null);
  protected readonly bankSaved = signal(false);
  protected readonly isSaving = signal(false);

  constructor() {
    this.dealsApi.getMyBankAccount().subscribe({
      next: (res) => {
        this.isLoading.set(false);
        if (res.success && res.data) {
          this.bankAccount.set(res.data);
          this.holderName.set(res.data.holderName);
          this.preselectBank(res.data.bankName);
        }
      },
      error: () => this.isLoading.set(false),
    });
    this.dealsApi.getLookups('banks').subscribe({
      next: (res) => {
        this.isLoadingBanks.set(false);
        if (res.success && res.data) {
          this.banks.set(res.data);
          const current = this.bankAccount();
          if (current) this.preselectBank(current.bankName);
        }
      },
      error: () => this.isLoadingBanks.set(false),
    });
  }

  /** The account DTO carries the bank name but no bank id — match by name. */
  private preselectBank(bankName: string): void {
    const match = this.banks().find((b) => b.name === bankName);
    if (match) this.selectedBankId.set(match.id);
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();
    if (this.isSaving()) return;
    const holder = this.holderName().trim();
    const iban = this.iban().replace(/[\s-]/g, '').toUpperCase();
    if (!holder || !iban) {
      this.bankError.set('bank_error_required');
      return;
    }
    if (!/^SA\d{22}$/.test(iban)) {
      this.bankError.set('bank_error_invalid_iban');
      return;
    }
    this.bankError.set(null);
    this.bankSaved.set(false);
    this.isSaving.set(true);
    this.dealsApi.saveBankAccount(holder, iban, this.selectedBankId()).subscribe({
      next: (response) => {
        this.isSaving.set(false);
        if (!response.success || !response.data) {
          this.bankError.set(this.bankErrorKey(response.errors?.[0]?.code));
          return;
        }
        this.bankAccount.set(response.data);
        this.iban.set('');
        this.bankSaved.set(true);
        // Came from the accept-deal flow: go straight back — the accept
        // page accepts the deal by itself as soon as the account exists.
        if (this.returnTo && this.returnTo.startsWith('/')) {
          void this.router.navigateByUrl(this.returnTo);
        }
      },
      error: () => {
        this.isSaving.set(false);
        this.bankError.set('bank_error_generic');
      },
    });
  }

  /** Back: to the page that sent the buyer here, or to /profile. */
  protected goBack(): void {
    if (this.returnTo && this.returnTo.startsWith('/')) {
      void this.router.navigateByUrl(this.returnTo);
    } else {
      void this.router.navigate(['/profile']);
    }
  }

  private bankErrorKey(code: string | undefined): string {
    switch (code) {
      case 'INVALID_IBAN':
        return 'bank_error_invalid_iban';
      case 'UNSUPPORTED_BANK':
        return 'bank_error_unsupported';
      case 'IBAN_EXISTS':
        return 'bank_error_exists';
      default:
        return 'bank_error_generic';
    }
  }
}
