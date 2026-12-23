import { Component, OnInit, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { DealsService, CompanyDealDetail, CompanyInstallment, LookupItem } from '../../core/services/deals.service';
import { ApiResponse } from '../../core/models/api-response.model';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * Company deal detail (deal details -company.png): real data only — the
 * backend's installments, statuses, actions and contract links. No sample
 * installments, no placeholder alert for the e-contract.
 */
@Component({
  selector: 'app-company-deal-detail',
  standalone: true,
  imports: [RouterLink, BottomNavComponent],
  template: `
    <div class="figma-screen" [attr.dir]="lang.isAr() ? 'rtl' : 'ltr'">
      <header class="figma-top-bar">
        <button type="button" class="figma-back-btn" (click)="goBack()" [attr.aria-label]="lang.t('back')">
          <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="#eb5757" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round">
            <polyline points="15 18 9 12 15 6"></polyline>
          </svg>
        </button>
        <h1 class="figma-header-title">{{ lang.t('company_deal_details') }}</h1>
        <div class="figma-top-spacer"></div>
      </header>

      <main class="figma-content">
        @if (isLoading()) {
          <div class="figma-card text-center loading-card">
            <p>{{ lang.t('company_loading') }}</p>
          </div>
        } @else if (!deal()) {
          <div class="figma-card text-center error-card">
            <p class="company-error">{{ lang.t('company_error') }}</p>
            <a routerLink="/company-deals" class="btn btn-outline-coral" style="margin-top: 1rem;">
              {{ lang.t('back') }}
            </a>
          </div>
        } @else if (deal(); as d) {
          <!-- 1. Company Information Card -->
          <section class="figma-card company-card">
            <div class="company-info-block">
              <h2 class="company-main-name">{{ d.counterpartyName }}</h2>
              <p class="company-sub-title">{{ d.title }} · {{ lang.t('company_role_' + d.role) }}</p>
            </div>
            <div class="company-code-pill">
              <span class="code-number">{{ d.number }}</span>
              <span class="code-icon" aria-hidden="true">📄</span>
            </div>
          </section>

          <!-- 2. Transaction Details Card -->
          <section class="figma-card">
            <h3 class="card-section-title">{{ lang.t('company_review_details') }}</h3>
            <div class="info-data-row">
              <span class="info-label">{{ lang.t('company_total_field') }}:</span>
              <span class="info-val price-val">
                <span class="sar-icon" aria-hidden="true">﷼</span>
                {{ d.totalAmount.toLocaleString() }}
              </span>
            </div>
            <div class="info-data-row">
              <span class="info-label">{{ lang.t('company_start_field') }}:</span>
              <span class="info-val date-val">{{ fmtDate(d.startDate) }}</span>
            </div>
            @if (d.details) {
              <div class="info-data-row">
                <span class="info-label">{{ lang.t('company_details_field') }}:</span>
                <span class="info-val" style="text-align: end;">{{ d.details }}</span>
              </div>
            }
            @if (d.counterpartyPhone) {
              <div class="info-data-row">
                <span class="info-label">{{ lang.t('company_phone_field') }}:</span>
                <span class="info-val" dir="ltr">{{ d.counterpartyPhone }}</span>
              </div>
            }
            <div class="info-data-row info-status-row">
              <span class="badge" [class]="dealStatusBadge(d.status)">{{ lang.t('company_status_' + d.status) }}</span>
            </div>
          </section>

          <!-- 3. Installments Schedule Card (real backend installments) -->
          <section class="figma-card">
            <h3 class="card-section-title">{{ lang.t('company_step_schedule') }}</h3>
            <div class="installments-table">
              @for (inst of d.installments; track inst.id) {
                <div class="installment-block">
                  <div class="installment-row">
                    <div class="inst-cell inst-name">
                      {{ inst.label || installmentFallbackLabel($index) }}
                    </div>
                    <div class="inst-cell inst-amount">
                      {{ inst.amount.toLocaleString() }}
                      <span class="sar-symbol-coral" aria-hidden="true">﷼</span>
                    </div>
                    <div class="inst-cell inst-date">
                      <span class="cal-emoji" aria-hidden="true">📅</span>
                      <span>{{ fmtDate(inst.dueDate) }}</span>
                    </div>
                    <div class="inst-cell inst-status">
                      <span class="status-pill" [class]="installmentPillClass(inst)">
                        {{ installmentStatusLabel(inst.status) }}
                      </span>
                    </div>
                  </div>
                  @if (inst.approvedAt) {
                    <div class="inst-penalty-line">
                      {{ lang.t('company_inst_approved') }}: {{ fmtDate(inst.approvedAt) }}
                    </div>
                  }
                  @if (inst.isFunded && inst.status !== 'paid') {
                    <div class="inst-penalty-line">
                      {{ lang.t('company_funded') }}
                    </div>
                  }
                  @if (isOverdue(inst)) {
                    <div class="inst-penalty-line">
                      {{ lang.t('company_inst_overdue_label') }}
                    </div>
                  }
                  @if (inst.penaltyAmount) {
                    <div class="inst-penalty-line">
                      {{ lang.t('company_penalty_applied') }}: {{ inst.penaltyAmount.toLocaleString() }} {{ lang.t('home_sar') }}
                    </div>
                  }
                  @if (inst.rejectionReason) {
                    <div class="inst-penalty-line">
                      {{ lang.t('company_reject_reason') }}: {{ inst.rejectionReason }}
                    </div>
                  }
                  @if (inst.availableActions.length || (d.availableActions.includes('fund') && inst.status !== 'paid' && !inst.isFunded)) {
                    <div class="inst-actions">
                      @if (inst.availableActions.includes('request_approval')) {
                        <button type="button" class="btn btn-sm btn-outline-coral" (click)="requestApproval(inst)">
                          {{ lang.t('company_request_approval') }}
                        </button>
                      }
                      @if (inst.availableActions.includes('approve')) {
                        <button type="button" class="btn btn-sm btn-black" (click)="openApproval(inst)">
                          {{ lang.t('company_approve') }}
                        </button>
                      }
                      @if (inst.availableActions.includes('reject')) {
                        <button type="button" class="btn btn-sm btn-outline-coral" (click)="toggleRejectInstallment(inst.id)">
                          {{ lang.t('company_reject_installment') }}
                        </button>
                      }
                      @if (d.availableActions.includes('fund') && inst.status !== 'paid' && !inst.isFunded) {
                        <button type="button" class="btn btn-sm btn-black" [disabled]="fundingId() === inst.id" (click)="fund(inst)">
                          {{ fundingId() === inst.id ? lang.t('company_funding') : lang.t('company_fund') }}
                        </button>
                      }
                    </div>
                  }
                  @if (rejectInstallmentId() === inst.id) {
                    <div class="reject-panel">
                      <select
                        class="wizard-select"
                        [value]="rejectInstallmentReasonId() ?? ''"
                        (change)="rejectInstallmentReasonId.set($any($event.target).value === '' ? null : +$any($event.target).value)"
                      >
                        <option value="">{{ lang.t('company_reject_reason') }}</option>
                        @for (r of installmentRejectReasons(); track r.id) {
                          <option [value]="r.id">{{ r.name }}</option>
                        }
                      </select>
                      <textarea
                        class="wizard-textarea"
                        rows="2"
                        maxlength="200"
                        [placeholder]="lang.t('company_reject_note')"
                        [value]="rejectInstallmentNote()"
                        (input)="rejectInstallmentNote.set($any($event.target).value)"
                      ></textarea>
                      <div class="reject-panel-actions">
                        <button
                          type="button"
                          class="btn btn-sm btn-black"
                          [disabled]="rejectInstallmentReasonId() === null"
                          (click)="confirmRejectInstallment(inst)"
                        >
                          {{ lang.t('company_reject_installment') }}
                        </button>
                        <button type="button" class="btn btn-sm btn-outline-coral" (click)="toggleRejectInstallment(inst.id)">
                          {{ lang.t('company_installment_cancel') }}
                        </button>
                      </div>
                    </div>
                  }
                </div>
              }
            </div>
          </section>

          <!-- 4. Approval Settings Card -->
          @if (d.approvalSendDaysBefore !== null || d.approvalResponseDays !== null || d.approvalNotes) {
            <section class="figma-card">
              <h3 class="card-section-title">{{ lang.t('company_approval_settings_title') }}</h3>
              <p class="notes-hint">{{ lang.t('company_approval_hint') }}</p>
              @if (d.approvalSendDaysBefore !== null) {
                <div class="info-data-row">
                  <span class="info-label">{{ lang.t('company_approval_send_q') }}:</span>
                  <span class="info-val">{{ d.approvalSendDaysBefore }} {{ lang.t('company_days') }}</span>
                </div>
              }
              @if (d.approvalResponseDays !== null) {
                <div class="info-data-row">
                  <span class="info-label">{{ lang.t('company_approval_response') }}:</span>
                  <span class="info-val">{{ d.approvalResponseDays }} {{ lang.t('company_days') }}</span>
                </div>
              }
              @if (d.approvalNotes) {
                <div class="info-data-row">
                  <span class="info-label">{{ lang.t('company_approval_notes') }}:</span>
                  <span class="info-val" style="text-align: end;">{{ d.approvalNotes }}</span>
                </div>
              }
            </section>
          }

          <!-- 5. Penalty Clause Card -->
          @if (d.penaltyPercent !== null || d.penaltyClauses) {
            <section class="figma-card">
              <h3 class="card-section-title">{{ lang.t('company_penalty_title') }}</h3>
              @if (d.penaltyPercent !== null) {
                <p class="penalty-percentage">{{ d.penaltyPercent }}% {{ lang.t('company_penalty_of_total') }}</p>
              }
              <p class="penalty-text-body">
                {{ lang.t('company_penalty_info') }}
              </p>
              @if (d.penaltyClauses) {
                <p class="penalty-text-body" style="margin-top: 0.5rem; color: #4b5563;">{{ d.penaltyClauses }}</p>
              }
            </section>
          }

          <!-- 6. Contract Card -->
          <section class="figma-card">
            <h3 class="card-section-title">{{ lang.t('company_contract_title') }}</h3>
            @if (d.hasContract && d.contractFileUrl) {
              <p class="contract-desc">{{ lang.t('company_contract_desc') }}</p>
              <button type="button" class="btn-contract-coral" (click)="openContract(d.contractFileUrl)">
                {{ lang.t('company_contract_view') }}
              </button>
            } @else {
              <p class="contract-desc">{{ lang.t('company_no_contract') }}</p>
            }
          </section>

          <!-- 7. E-contract download (generated from the deal data) -->
          <button type="button" class="btn-figma-primary" (click)="downloadEContract()">
            {{ lang.t('company_econtract') }}
          </button>

          <!-- 8. Deal actions, driven by the backend's availableActions:
               buyer accept/reject while pending, seller cancel while the
               buyer has not accepted yet. -->
          @if (d.availableActions.includes('accept')) {
            <label class="accept-terms-row">
              <input type="checkbox" [checked]="acceptTerms()" (change)="acceptTerms.set($any($event.target).checked)" />
              <span>{{ lang.t('company_accept_terms') }}</span>
            </label>
            <button type="button" class="btn-figma-primary" [disabled]="!acceptTerms()" (click)="accept()">
              {{ lang.t('company_accept') }}
            </button>
          }
          @if (d.availableActions.includes('reject')) {
            <button type="button" class="btn-figma-primary btn-figma-outline" (click)="toggleRejectDeal()">
              {{ lang.t('company_reject') }}
            </button>
            @if (showRejectDeal()) {
              <div class="reject-panel">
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
                <div class="reject-panel-actions">
                  <button type="button" class="btn btn-sm btn-black" [disabled]="rejectReasonId() === null" (click)="confirmRejectDeal()">
                    {{ lang.t('company_reject') }}
                  </button>
                  <button type="button" class="btn btn-sm btn-outline-coral" (click)="toggleRejectDeal()">
                    {{ lang.t('company_installment_cancel') }}
                  </button>
                </div>
              </div>
            }
          }
          @if (d.availableActions.includes('cancel')) {
            @if (!showCancel()) {
              <button type="button" class="btn-figma-primary btn-figma-outline" (click)="showCancel.set(true)">
                {{ lang.t('company_cancel') }}
              </button>
            } @else {
              <div class="reject-panel">
                <p class="penalty-text-body">{{ lang.t('company_cancel_confirm_text') }}</p>
                <div class="reject-panel-actions">
                  <button type="button" class="btn btn-sm btn-black" (click)="confirmCancel()">
                    {{ lang.t('company_confirm_cancel') }}
                  </button>
                  <button type="button" class="btn btn-sm btn-outline-coral" (click)="showCancel.set(false)">
                    {{ lang.t('company_installment_cancel') }}
                  </button>
                </div>
              </div>
            }
          }
          @if (error()) {
            <div class="error-banner" role="alert">
              ⚠️ {{ error() }}
            </div>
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
      transition: transform 0.15s ease;

      &:active {
        transform: scale(0.92);
      }
    }

    .figma-header-title {
      font-size: 1.25rem;
      font-weight: 850;
      color: #eb5757;
      margin: 0;
      text-align: center;
      flex: 1;
    }

    .figma-top-spacer {
      width: 28px;
    }

    .figma-content {
      width: min(720px, calc(100% - 1.5rem));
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

    .company-info-block {
      min-width: 0;
    }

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

    .code-icon {
      font-size: 0.8rem;
    }

    .card-section-title {
      font-size: 1.05rem;
      font-weight: 850;
      color: #111827;
      margin: 0 0 1rem;
    }

    .info-data-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 0.55rem 0;

      &:not(:last-child) {
        border-bottom: 1px solid #f8fafc;
      }
    }

    .info-label {
      color: #9ca3af;
      font-size: 0.88rem;
      font-weight: 600;
    }

    .info-val {
      font-size: 0.95rem;
      font-weight: 750;
      color: #111827;
      display: inline-flex;
      align-items: center;
      gap: 0.3rem;
    }

    .price-val {
      font-size: 1.05rem;
      font-weight: 850;
    }

    .sar-icon {
      font-size: 0.85rem;
      font-weight: 700;
      color: #111827;
    }

    .installments-table {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
    }

    .installment-block {
      padding: 0.5rem 0;
      &:not(:last-child) {
        border-bottom: 1px solid #f1f5f9;
      }
    }

    .installment-row {
      display: grid;
      grid-template-columns: minmax(0, 1.1fr) auto auto minmax(0, 1fr);
      align-items: center;
      gap: 0.5rem;
      font-size: 0.82rem;
    }

    /* Below 400px the 4-column grid squeezes: let the row wrap instead. */
    @media (max-width: 400px) {
      .installment-row {
        display: flex;
        flex-wrap: wrap;
        row-gap: 0.35rem;
      }
      .inst-name {
        flex: 1 1 100%;
      }
      .inst-status {
        margin-inline-start: auto;
      }
    }

    .info-status-row {
      justify-content: flex-end;
    }

    .inst-cell {
      white-space: nowrap;
    }

    .inst-name {
      font-weight: 800;
      color: #111827;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .inst-amount {
      font-weight: 800;
      color: #111827;
      display: inline-flex;
      align-items: center;
      gap: 0.2rem;
    }

    .sar-symbol-coral {
      color: #eb5757;
      font-size: 0.8rem;
      font-weight: 800;
    }

    .inst-date {
      color: #6b7280;
      font-size: 0.76rem;
      display: inline-flex;
      align-items: center;
      gap: 0.25rem;
    }

    .cal-emoji {
      font-size: 0.75rem;
      filter: saturate(1.2);
    }

    .inst-status {
      text-align: end;
    }

    .status-pill {
      display: inline-flex;
      align-items: center;
      padding: 3px 9px;
      border-radius: 999px;
      font-size: 0.73rem;
      font-weight: 750;
      line-height: 1.3;
      white-space: normal;
    }

    .pill-paid {
      background: #ecfdf5;
      color: #10b981;
    }

    .pill-pending {
      background: #fef2f2;
      color: #eb5757;
    }

    .pill-upcoming {
      background: #f3f4f6;
      color: #9ca3af;
    }

    .pill-rejected {
      background: #fef2f2;
      color: #b91c1c;
    }

    .pill-overdue {
      background: #fffbeb;
      color: #b45309;
    }

    .pill-penalty {
      background: #7f1d1d;
      color: #ffffff;
    }

    .inst-penalty-line {
      font-size: 0.78rem;
      font-weight: 700;
      color: #b91c1c;
      margin-top: 0.35rem;
    }

    .inst-actions {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem;
      margin-top: 0.6rem;
    }

    .reject-panel {
      display: flex;
      flex-direction: column;
      gap: 0.6rem;
      margin-top: 0.75rem;
      padding: 0.75rem;
      background: #f9fafb;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
    }

    .reject-panel-actions {
      display: flex;
      gap: 0.5rem;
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

    .wizard-select {
      width: 100%;
      min-height: 44px;
      border: 1px solid #d1d5db;
      border-radius: 12px;
      padding: 0.5rem 0.85rem;
      font-family: inherit;
      font-size: 0.9rem;
      outline: none;
      background: #fff;
    }

    .notes-hint {
      font-size: 0.85rem;
      color: #6b7280;
      line-height: 1.7;
      margin: 0 0 0.75rem;
    }

    .penalty-percentage {
      font-size: 0.88rem;
      font-weight: 700;
      color: #4b5563;
      margin: 0 0 0.5rem;
    }

    .penalty-text-body {
      font-size: 0.82rem;
      color: #9ca3af;
      line-height: 1.6;
      margin: 0;
    }

    .contract-desc {
      font-size: 0.82rem;
      color: #9ca3af;
      margin: 0 0 1rem;
      line-height: 1.5;
    }

    .btn-contract-coral {
      width: 100%;
      height: 48px;
      background: #eb5757;
      color: #ffffff;
      border: none;
      border-radius: 12px;
      font-size: 0.98rem;
      font-weight: 800;
      font-family: inherit;
      cursor: pointer;
      transition: background 0.2s, transform 0.15s ease;
      box-shadow: 0 4px 14px rgba(235, 87, 87, 0.25);

      &:hover {
        background: #d84545;
      }
      &:active {
        transform: translateY(1px);
      }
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
      transition: background 0.2s, transform 0.15s ease;
      display: flex;
      align-items: center;
      justify-content: center;

      &:hover {
        background: #000000;
      }
      &:active {
        transform: translateY(1px);
      }
      &:disabled {
        opacity: 0.5;
        cursor: not-allowed;
      }
    }

    .btn-figma-outline {
      background: #ffffff;
      color: #eb5757;
      border: 1.5px solid #eb5757;
      box-shadow: none;
      &:hover {
        background: #fef2f2;
      }
    }

    .btn-figma-danger {
      color: #b91c1c;
      border-color: #fecaca;
      &:hover {
        background: #fef2f2;
      }
    }

    .accept-terms-row {
      display: flex;
      align-items: center;
      gap: 0.6rem;
      font-size: 0.9rem;
      font-weight: 700;
      color: #374151;
      cursor: pointer;
      margin-top: 0.5rem;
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
export class CompanyDealDetailComponent implements OnInit {
  private readonly dealsService = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly lang = inject(LanguageService);

  protected readonly deal = signal<CompanyDealDetail | null>(null);
  protected readonly isLoading = signal(true);
  protected readonly error = signal('');
  protected readonly rejectReasons = signal<LookupItem[]>([]);
  protected readonly installmentRejectReasons = signal<LookupItem[]>([]);
  protected readonly acceptTerms = signal(false);
  protected readonly showRejectDeal = signal(false);
  protected readonly rejectReasonId = signal<number | null>(null);
  protected readonly rejectNote = signal('');
  protected readonly rejectInstallmentId = signal<number | null>(null);
  protected readonly rejectInstallmentReasonId = signal<number | null>(null);
  protected readonly rejectInstallmentNote = signal('');
  protected readonly showCancel = signal(false);
  protected readonly fundingId = signal<number | null>(null);

  protected dealId = 0;

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    this.dealId = Number(this.route.snapshot.paramMap.get('id'));
    this.load();
    this.dealsService.getLookups('company-reject-reasons').subscribe({
      next: (res) => this.rejectReasons.set(res.data ?? []),
      error: () => {},
    });
    this.dealsService.getLookups('installment-reject-reasons').subscribe({
      next: (res) => this.installmentRejectReasons.set(res.data ?? []),
      error: () => {},
    });
  }

  protected goBack(): void {
    if (globalThis.history && globalThis.history.length > 1) {
      globalThis.history.back();
    } else {
      void this.router.navigate(['/company-deals']);
    }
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

  protected installmentFallbackLabel(index: number): string {
    const ordinals = this.lang.isAr()
      ? ['الأولى', 'الثانية', 'الثالثة', 'الرابعة', 'الخامسة', 'السادسة', 'السابعة', 'الثامنة', 'التاسعة', 'العاشرة']
      : [];
    return this.lang.isAr()
      ? `الدفعة ${ordinals[index] ?? (index + 1)}`
      : `Installment ${index + 1}`;
  }

  /** The API exposes three design installment states only. */
  protected installmentStatusLabel(status: CompanyInstallment['status']): string {
    switch (status) {
      case 'paid':
        return `• ${this.lang.t('company_inst_paid_label')}`;
      case 'awaiting_approval':
        return `• ${this.lang.t('company_inst_awaiting_label')}`;
      case 'upcoming':
        return `• ${this.lang.t('company_inst_upcoming_label')}`;
    }
  }

  protected isOverdue(inst: CompanyInstallment): boolean {
    if (inst.status === 'paid') return false;
    const today = new Date();
    const todayKey = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
    return inst.dueDate < todayKey;
  }

  protected installmentPillClass(inst: CompanyInstallment): string {
    if (inst.penaltyAmount) return 'pill-penalty';
    if (inst.rejectionReason) return 'pill-rejected';
    if (this.isOverdue(inst)) return 'pill-overdue';
    switch (inst.status) {
      case 'paid':
        return 'pill-paid';
      case 'awaiting_approval':
        return 'pill-pending';
      case 'upcoming':
        return 'pill-upcoming';
    }
  }
  protected dealStatusBadge(status: string): string {
    switch (status) {
      case 'active':
      case 'completed':
        return 'badge-success';
      case 'pending':
        return 'badge-warning';
      case 'rejected':
      case 'cancelled':
        return 'badge-danger';
      default:
        return 'badge-neutral';
    }
  }

  protected openContract(url?: string | null): void {
    if (url) window.open(url, '_blank');
  }

  protected downloadEContract(): void {
    this.error.set('');
    this.dealsService.downloadCompanyEContract(this.dealId).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `e-contract-${this.deal()?.number ?? this.dealId}.pdf`;
        document.body.appendChild(a);
        a.click();
        a.remove();
        URL.revokeObjectURL(url);
      },
      error: () => this.error.set(this.lang.t('company_error')),
    });
  }

  protected openApproval(inst: CompanyInstallment): void {
    void this.router.navigate(['/company-deals', this.dealId, 'installments', inst.id, 'approve']);
  }

  protected toggleRejectInstallment(installmentId: number): void {
    this.rejectInstallmentId.set(this.rejectInstallmentId() === installmentId ? null : installmentId);
    this.rejectInstallmentReasonId.set(null);
    this.rejectInstallmentNote.set('');
  }

  protected toggleRejectDeal(): void {
    this.showRejectDeal.set(!this.showRejectDeal());
    if (!this.showRejectDeal()) {
      this.rejectReasonId.set(null);
      this.rejectNote.set('');
    }
  }

  private load(): void {
    this.isLoading.set(true);
    this.dealsService.getCompanyDeal(this.dealId).subscribe({
      next: (res) => {
        this.deal.set(res.data ?? null);
        this.isLoading.set(false);
      },
      error: () => this.isLoading.set(false),
    });
  }

  private refresh(action: (id: number) => Observable<ApiResponse<CompanyDealDetail>>): void {
    this.error.set('');
    action(this.dealId).subscribe({
      next: (res) => {
        if (res.data) this.deal.set(res.data);
        else this.load();
      },
      error: () => this.error.set(this.lang.t('company_error')),
    });
  }

  private refreshInstallment(action: (dealId: number, installmentId: number) => Observable<ApiResponse<CompanyDealDetail>>, installmentId: number): void {
    this.error.set('');
    action(this.dealId, installmentId).subscribe({
      next: (res) => {
        if (res.data) this.deal.set(res.data);
        else this.load();
      },
      error: () => this.error.set(this.lang.t('company_error')),
    });
  }

  protected accept(): void { this.refresh((id) => this.dealsService.acceptCompanyDeal(id)); }

  protected confirmRejectDeal(): void {
    const reasonId = this.rejectReasonId();
    if (reasonId === null) return;
    this.error.set('');
    this.dealsService.rejectCompanyDeal(this.dealId, reasonId, this.rejectNote().trim() || undefined).subscribe({
      next: (res) => {
        if (res.data) this.deal.set(res.data);
        else this.load();
        this.showRejectDeal.set(false);
      },
      error: () => this.error.set(this.lang.t('company_error')),
    });
  }

  protected requestApproval(inst: CompanyInstallment): void {
    this.refreshInstallment((d, i) => this.dealsService.requestInstallmentApproval(d, i), inst.id);
  }

  protected confirmRejectInstallment(inst: CompanyInstallment): void {
    const reasonId = this.rejectInstallmentReasonId();
    if (reasonId === null) return;
    this.error.set('');
    this.dealsService.rejectInstallment(
      this.dealId, inst.id, reasonId, this.rejectInstallmentNote().trim() || undefined,
    ).subscribe({
      next: (res) => {
        if (res.data) this.deal.set(res.data);
        else this.load();
        this.rejectInstallmentId.set(null);
        this.rejectInstallmentReasonId.set(null);
        this.rejectInstallmentNote.set('');
      },
      error: () => this.error.set(this.lang.t('company_error')),
    });
  }

  protected confirmCancel(): void {
    this.showCancel.set(false);
    this.refresh((id) => this.dealsService.cancelCompanyDeal(id));
  }

  protected fund(inst: CompanyInstallment): void {
    this.error.set('');
    this.fundingId.set(inst.id);
    this.dealsService.fundInstallment(this.dealId, inst.id).subscribe({
      next: (res) => {
        this.fundingId.set(null);
        const url = res.data?.redirectUrl;
        if (url) {
          window.location.href = url;
        } else {
          this.load();
        }
      },
      error: () => {
        this.fundingId.set(null);
        this.error.set(this.lang.t('company_error'));
      },
    });
  }
}
