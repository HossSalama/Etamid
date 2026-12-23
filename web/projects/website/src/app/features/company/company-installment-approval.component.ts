import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { DealsService, CompanyDealDetail, CompanyInstallment, LookupItem } from '../../core/services/deals.service';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * Payment approval screen (Payment approval.png): the buyer reviews one
 * installment and approves it — or rejects it with a reason (the design's
 * step-3 note and the backend both require approve-or-reject-with-reason,
 * even though the screen itself shows only the approve button).
 */
@Component({
  selector: 'app-company-installment-approval',
  standalone: true,
  imports: [BottomNavComponent],
  template: `
    <div class="figma-screen" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'">
      <header class="figma-top-bar">
        <button type="button" class="figma-back-btn" (click)="goBack()" [attr.aria-label]="lang.t('back')">
          <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="#eb5757" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round">
            <polyline points="15 18 9 12 15 6"></polyline>
          </svg>
        </button>
        <h1 class="figma-header-title">{{ lang.t('company_approval_title') }}</h1>
        <div class="figma-top-spacer"></div>
      </header>

      <main class="figma-content">
        @if (isLoading()) {
          <div class="figma-card text-center loading-card">
            <p>{{ lang.t('company_loading') }}</p>
          </div>
        } @else if (!deal() || !installment()) {
          <div class="figma-card text-center error-card">
            <p class="company-error">{{ lang.t('company_error') }}</p>
            <button type="button" class="btn btn-outline-coral" style="margin-top: 1rem;" (click)="goBack()">
              {{ lang.t('back') }}
            </button>
          </div>
        } @else if (deal(); as d) {
          @if (installment(); as inst) {
            <!-- Deal header card -->
            <section class="figma-card company-card">
              <div class="company-info-block">
                <h2 class="company-main-name">{{ d.counterpartyName }}</h2>
                <p class="company-sub-title">{{ d.title }}</p>
              </div>
              <div class="company-code-pill">
                <span class="code-number">{{ d.number }}</span>
                <span class="code-icon" aria-hidden="true">📄</span>
              </div>
            </section>

            <!-- Installment details card -->
            <section class="figma-card">
              <div class="card-title-row">
                <h3 class="card-section-title">{{ lang.t('company_installment_details') }}</h3>
                <span class="installment-label-pill">{{ inst.label || fallbackLabel() }}</span>
              </div>
              <div class="info-data-row">
                <span class="info-label">{{ lang.t('company_installment_amount_label') }}:</span>
                <span class="info-val price-val">
                  <span class="sar-icon" aria-hidden="true">﷼</span>
                  {{ inst.amount.toLocaleString() }}
                </span>
              </div>
              <div class="info-data-row">
                <span class="info-label">{{ lang.t('company_installment_due') }}:</span>
                <span class="info-val date-val">{{ fmtDate(inst.dueDate) }}</span>
              </div>
              @if (inst.approvalDeadlineAt) {
                <div class="info-data-row">
                  <span class="info-label">{{ lang.t('company_approval_response') }}:</span>
                  <span class="info-val date-val">{{ fmtDate(inst.approvalDeadlineAt) }}</span>
                </div>
              }
              @if (inst.penaltyAmount) {
                <div class="info-data-row">
                  <span class="info-label">{{ lang.t('company_penalty_applied') }}:</span>
                  <span class="info-val" style="color: #b91c1c;">{{ inst.penaltyAmount.toLocaleString() }} {{ lang.t('home_sar') }}</span>
                </div>
              }
            </section>

            <!-- Notes card: the hint always shows; seller notes below it when present. -->
            <section class="figma-card">
              <h3 class="card-section-title">{{ lang.t('company_approval_notes_title') }}</h3>
              <p class="notes-text">{{ lang.t('company_approval_hint') }}</p>
              @if (d.approvalNotes) {
                <p class="notes-text notes-creator">{{ d.approvalNotes }}</p>
              }
            </section>

            @if (error()) {
              <div class="error-banner" role="alert">
                ⚠️ {{ error() }}
              </div>
            }

            <button
              type="button"
              class="btn-figma-primary"
              [disabled]="isBusy() || !inst.availableActions.includes('approve')"
              (click)="approve()"
            >
              {{ lang.t('company_approve_installment') }}
            </button>

            @if (inst.availableActions.includes('reject')) {
              <div class="reject-block">
                <select
                  class="wizard-select"
                  [value]="rejectReasonId() ?? ''"
                  (change)="rejectReasonId.set($any($event.target).value === '' ? null : +$any($event.target).value)"
                >
                  <option value="">{{ lang.t('company_reject_reason') }}</option>
                  @for (r of rejectReasons(); track r.id) {
                    <option [value]="r.id">{{ r.name }}</option>
                  }
                </select>
                <textarea
                  class="wizard-textarea"
                  rows="2"
                  maxlength="200"
                  [placeholder]="lang.t('company_reject_note')"
                  [value]="rejectNote()"
                  (input)="rejectNote.set($any($event.target).value)"
                ></textarea>
                <button
                  type="button"
                  class="btn-figma-primary btn-figma-outline"
                  [disabled]="isBusy() || rejectReasonId() === null"
                  (click)="reject()"
                >
                  {{ lang.t('company_reject_installment_btn') }}
                </button>
              </div>
            }
          }
        }
      </main>

      <app-bottom-nav activeNav="company" />
    </div>
  `,
  styles: [`
    .figma-screen {
      width: 100%;
      max-width: 100%;
      min-height: 100vh;
      background-color: #f8fafc;
      padding-bottom: 96px;
      position: relative;
      overflow-x: hidden;
      font-family: 'Cairo', -apple-system, BlinkMacSystemFont, sans-serif;
    }
    .figma-top-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 1rem 1.25rem;
      background: #ffffff;
      border-bottom: 1px solid #f1f5f9;
      position: sticky;
      top: 0;
      z-index: 50;
    }
    .figma-back-btn {
      background: none;
      border: none;
      cursor: pointer;
      padding: 0.35rem;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      color: #eb5757;
    }
    .figma-header-title {
      font-size: 1.25rem;
      font-weight: 850;
      color: #eb5757;
      margin: 0;
      text-align: center;
      flex: 1;
    }
    .figma-top-spacer { width: 28px; }
    .figma-content {
      width: min(540px, calc(100% - 1.5rem));
      margin: 1.25rem auto 2.5rem;
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }
    .figma-card {
      background: #ffffff;
      border-radius: 18px;
      padding: 1.25rem 1.35rem;
      border: 1px solid #f1f5f9;
      box-shadow: 0 4px 18px rgba(17, 24, 39, 0.03);
    }
    .company-card {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 1rem;
    }
    .company-info-block { min-width: 0; }
    .company-main-name {
      font-size: 1.05rem;
      font-weight: 850;
      color: #111827;
      margin: 0 0 0.2rem;
    }
    .company-sub-title {
      font-size: 0.82rem;
      color: #6b7280;
      margin: 0;
      font-weight: 600;
    }
    .company-code-pill {
      display: inline-flex;
      align-items: center;
      gap: 0.35rem;
      background: #ffe4e6;
      color: #eb5757;
      padding: 0.35rem 0.75rem;
      border-radius: 999px;
      font-weight: 800;
      font-size: 0.85rem;
      flex-shrink: 0;
    }
    .card-section-title {
      font-size: 1.05rem;
      font-weight: 850;
      color: #111827;
      margin: 0 0 1rem;
    }
    /* Title row: the installment pill sits next to the title, not below it. */
    .card-title-row {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 0.75rem;
      flex-wrap: wrap;
      margin-bottom: 1rem;
    }
    .card-title-row .card-section-title {
      margin: 0;
    }
    .card-title-row .installment-label-pill {
      margin-bottom: 0;
    }
    .notes-creator {
      color: #374151;
      font-weight: 700;
      margin-top: 0.75rem;
      padding-top: 0.75rem;
      border-top: 1px solid #f1f5f9;
    }
    .installment-label-pill {
      display: inline-block;
      background: #dbeafe;
      color: #1d4ed8;
      padding: 0.35rem 0.9rem;
      border-radius: 999px;
      font-weight: 800;
      font-size: 0.85rem;
      margin-bottom: 0.75rem;
    }
    .info-data-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 0.55rem 0;
      &:not(:last-child) { border-bottom: 1px solid #f8fafc; }
    }
    .info-label { color: #9ca3af; font-size: 0.88rem; font-weight: 600; }
    .info-val {
      font-size: 0.95rem;
      font-weight: 750;
      color: #111827;
      display: inline-flex;
      align-items: center;
      gap: 0.3rem;
    }
    .price-val { font-size: 1.05rem; font-weight: 850; }
    .sar-icon { font-size: 0.85rem; font-weight: 700; color: #111827; }
    .notes-text {
      font-size: 0.88rem;
      color: #6b7280;
      line-height: 1.7;
      margin: 0;
    }
    .btn-figma-primary {
      width: 100%;
      min-height: 52px;
      background: #111827;
      color: #ffffff;
      border: none;
      border-radius: 14px;
      font-size: 1.05rem;
      font-weight: 850;
      font-family: inherit;
      cursor: pointer;
      margin-top: 0.5rem;
      box-shadow: 0 6px 20px rgba(17, 24, 39, 0.15);
      display: flex;
      align-items: center;
      justify-content: center;
      &:disabled { opacity: 0.5; cursor: not-allowed; }
    }
    .btn-figma-outline {
      background: #ffffff;
      color: #eb5757;
      border: 1.5px solid #eb5757;
      box-shadow: none;
      &:hover { background: #fef2f2; }
    }
    .reject-block {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
    }
    .wizard-select {
      width: 100%;
      min-height: 48px;
      border: 1px solid #d1d5db;
      border-radius: 12px;
      padding: 0.6rem 0.85rem;
      font-family: inherit;
      font-size: 0.9rem;
      background: #ffffff;
      outline: none;
      &:focus {
        border-color: #eb5757;
        box-shadow: 0 0 0 3px rgba(235, 87, 87, 0.14);
      }
    }
    .wizard-textarea {
      width: 100%;
      min-height: 64px;
      border: 1px solid #d1d5db;
      border-radius: 12px;
      padding: 0.6rem 0.85rem;
      font-family: inherit;
      font-size: 0.9rem;
      outline: none;
      resize: vertical;
      &:focus {
        border-color: #eb5757;
        box-shadow: 0 0 0 3px rgba(235, 87, 87, 0.14);
      }
    }
    .error-banner {
      background: #fef2f2;
      color: #b91c1c;
      padding: 0.75rem 1rem;
      border-radius: 12px;
      font-size: 0.85rem;
      font-weight: 700;
      text-align: center;
    }
    .loading-card, .error-card {
      padding: 3rem 1.5rem;
      text-align: center;
    }
  `],
})
export class CompanyInstallmentApprovalComponent implements OnInit {
  private readonly dealsService = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly lang = inject(LanguageService);

  protected readonly deal = signal<CompanyDealDetail | null>(null);
  protected readonly installment = signal<CompanyInstallment | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly isBusy = signal(false);
  protected readonly error = signal('');
  protected readonly rejectReasons = signal<LookupItem[]>([]);
  protected readonly rejectReasonId = signal<number | null>(null);
  protected readonly rejectNote = signal('');

  private dealId = 0;
  private installmentId = 0;

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    this.dealId = Number(this.route.snapshot.paramMap.get('id'));
    this.installmentId = Number(this.route.snapshot.paramMap.get('installmentId'));
    this.dealsService.getLookups('installment-reject-reasons').subscribe({
      next: (res) => this.rejectReasons.set(res.data ?? []),
      error: () => {},
    });
    this.dealsService.getCompanyDeal(this.dealId).subscribe({
      next: (res) => {
        const d = res.data ?? null;
        this.deal.set(d);
        this.installment.set(d?.installments.find((i) => i.id === this.installmentId) ?? null);
        this.isLoading.set(false);
      },
      error: () => this.isLoading.set(false),
    });
  }

  protected goBack(): void {
    void this.router.navigate(['/company-deals', this.dealId]);
  }

  protected fmtDate(dateStr?: string | null): string {
    if (!dateStr) return '';
    try {
      const d = new Date(dateStr);
      if (isNaN(d.getTime())) return dateStr;
      return `${d.getDate()}/${d.getMonth() + 1}/${d.getFullYear()}`;
    } catch {
      return dateStr;
    }
  }

  protected fallbackLabel(): string {
    const inst = this.installment();
    const d = this.deal();
    if (!inst || !d) return '';
    const index = d.installments.findIndex((i) => i.id === inst.id);
    const ordinals = this.lang.isAr()
      ? ['الأولى', 'الثانية', 'الثالثة', 'الرابعة', 'الخامسة', 'السادسة', 'السابعة', 'الثامنة', 'التاسعة', 'العاشرة']
      : [];
    return this.lang.isAr()
      ? `الدفعة ${ordinals[index] ?? (index + 1)}`
      : `Installment ${index + 1}`;
  }

  protected approve(): void {
    this.error.set('');
    this.isBusy.set(true);
    this.dealsService.approveInstallment(this.dealId, this.installmentId).subscribe({
      next: () => this.goBack(),
      error: () => {
        this.isBusy.set(false);
        this.error.set(this.lang.t('company_error'));
      },
    });
  }

  protected reject(): void {
    const reasonId = this.rejectReasonId();
    if (reasonId === null) return;
    this.error.set('');
    this.isBusy.set(true);
    this.dealsService.rejectInstallment(
      this.dealId, this.installmentId, reasonId, this.rejectNote().trim() || undefined,
    ).subscribe({
      next: () => this.goBack(),
      error: () => {
        this.isBusy.set(false);
        this.error.set(this.lang.t('company_error'));
      },
    });
  }
}
