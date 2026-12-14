import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, debounceTime, filter, map, merge, of, switchMap } from 'rxjs';
import { ActivatedRoute, Router } from '@angular/router';
import {
  DealsService, CompanyInstallmentInput, CreateCompanyDealRequest, Counterparty,
} from '../../core/services/deals.service';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { AppHeaderComponent } from '../../core/components/app-header/app-header.component';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * Company deal wizard: 5 steps exactly like the design —
 * 1 details, 2 schedule, 3 approval settings, 4 penalty, 5 review —
 * then a success screen. Create auto-submits: the deal is created and
 * submitted in one save, so it is Pending and the counterparty is notified
 * at creation (the design success text promises "وسيتم إشعار الطرف الآخر").
 * There is no submit button on the detail page anymore.
 */
@Component({
  selector: 'app-company-deal-wizard',
  standalone: true,
  imports: [AppHeaderComponent, BottomNavComponent],
  template: `
    <div class="app-screen company-page">
      <app-header
        [title]="editId() ? lang.t('company_edit') : lang.t('home_create_deal')"
        backUrl="/company-deals"
      />

      <main class="app-page-shell">
        @if (error()) {
          <div class="app-card" style="background: #fef2f2; border-color: #fecaca; color: #b91c1c; font-weight: 700;">
            ⚠️ {{ error() }}
          </div>
        }

        <!-- Stepper (design order: 1 details → 2 schedule → 3 approval → 4 penalty → 5 review) -->
        <ol class="wizard-stepper" dir="rtl">
          @for (s of steps; track s.n) {
            <li class="wizard-step" [class.current]="step() === s.n" [class.done]="step() > s.n">
              <button
                type="button"
                class="wizard-step-dot"
                [disabled]="s.n >= step()"
                (click)="goToStep(s.n)"
              >
                @if (step() > s.n) { ✓ } @else { {{ s.n }} }
              </button>
              <span class="wizard-step-label">{{ lang.t(s.key) }}</span>
            </li>
          }
        </ol>

        @if (isLoading()) {
          <div class="app-card text-center" style="padding: 2.5rem; text-align: center;">
            <p>{{ lang.t('company_loading') }}</p>
          </div>
        } @else {
          <form class="app-card wizard-card" (submit)="$event.preventDefault()">
            <!-- ============ STEP 1: details ============ -->
            @if (step() === 1) {
              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_name_field') }}</label>
                <input
                  type="text"
                  class="wizard-input"
                  [value]="counterpartyName()"
                  (input)="counterpartyName.set($any($event.target).value)"
                  maxlength="200"
                />
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_title_field') }}</label>
                <input
                  type="text"
                  class="wizard-input"
                  [value]="title()"
                  (input)="title.set($any($event.target).value)"
                  maxlength="150"
                />
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_phone_field') }}</label>
                @if (editId()) {
                  <input type="text" class="wizard-input" [value]="counterparty()" readonly />
                } @else {
                  <div class="wizard-lookup-row">
                    <input
                      type="text"
                      class="wizard-input"
                      dir="ltr"
                      autocomplete="off"
                      [placeholder]="lang.t('deal_counterparty_placeholder')"
                      [value]="counterparty()"
                      [attr.aria-expanded]="counterpartyResults().length > 0"
                      aria-controls="companyLookupResults"
                      (input)="onCounterpartyInput($any($event.target).value)"
                    />
                    <button type="button" class="btn btn-outline-coral" [disabled]="isLookingUp() || counterparty().trim().length < 2" (click)="lookup()">
                      {{ lang.t('company_lookup') }}
                    </button>
                  </div>
                  @if (isLookingUp()) {
                    <small class="lookup-status" role="status" aria-live="polite">{{ lang.t('deal_lookup_checking') }}</small>
                  }
                  @if (counterpartyResults().length > 0) {
                    <div id="companyLookupResults" class="lookup-results" role="listbox" [attr.aria-label]="lang.t('deal_lookup_results_label')">
                      @for (result of counterpartyResults(); track result.sellerId) {
                        <button type="button" class="lookup-result" role="option" aria-selected="false" (click)="selectCounterparty(result)">
                          @if (result.avatarUrl) {
                            <img class="lookup-avatar" [src]="result.avatarUrl" alt="" />
                          } @else {
                            <span class="lookup-avatar lookup-avatar-fallback" aria-hidden="true">{{ result.name.charAt(0) }}</span>
                          }
                          <span class="lookup-result-main">
                            <strong>{{ result.name }}</strong>
                            @if (result.storeName) {
                              <small>{{ result.storeName }}</small>
                            }
                            <small class="lookup-result-meta">
                              <span dir="ltr">{{ result.code }}</span>
                              @if (result.emailVerified) {
                                <span>✓ {{ lang.t('deal_lookup_email_verified') }}</span>
                              }
                              @if (result.nafathVerified) {
                                <span>✓ {{ lang.t('deal_lookup_nafath_verified') }}</span>
                              }
                              @if (result.rating > 0) {
                                <span>★ {{ result.rating }} {{ lang.t('deal_lookup_rating') }}</span>
                              }
                              @if (result.successfulDeals > 0) {
                                <span>{{ result.successfulDeals }} {{ lang.t('deal_lookup_deals') }}</span>
                              }
                            </small>
                          </span>
                        </button>
                      }
                    </div>
                  } @else if (lookupSearchDone() && !counterpartyPreview()) {
                    <small class="lookup-empty" role="status" aria-live="polite">{{ lang.t('company_lookup_not_found') }}</small>
                  }
                  @if (counterpartyPreview(); as preview) {
                    <div class="badge badge-success" role="status" [attr.aria-label]="lang.t('deal_lookup_selected')" style="margin-top: 0.5rem; width: fit-content; max-width: 100%; padding: 0.4rem 0.8rem;">
                      ✓ {{ preview.name }} ({{ preview.code }})
                      @if (preview.emailVerified) {
                        <span>✓ {{ lang.t('deal_lookup_email_verified') }}</span>
                      }
                      @if (preview.nafathVerified) {
                        <span>✓ {{ lang.t('deal_lookup_nafath_verified') }}</span>
                      }
                    </div>
                  }
                  @if (lookupError()) {
                    <div class="badge badge-danger" role="alert" style="margin-top: 0.5rem; padding: 0.4rem 0.8rem;">
                      {{ lang.t('deal_lookup_error') }}
                    </div>
                  }
                }
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_details_field') }}</label>
                <textarea
                  class="wizard-textarea"
                  rows="3"
                  [placeholder]="lang.t('company_details_placeholder')"
                  [value]="details()"
                  (input)="details.set($any($event.target).value)"
                  maxlength="200"
                ></textarea>
                <span class="wizard-counter">({{ details().length }}/200)</span>
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_total_field') }}</label>
                <div class="wizard-input-suffix-wrap">
                  <input
                    type="number"
                    class="wizard-input wizard-input-with-suffix"
                    dir="ltr"
                    min="0"
                    step="0.01"
                    [value]="total()"
                    (input)="total.set(+$any($event.target).value)"
                  />
                  <span class="wizard-input-suffix" aria-hidden="true">ر.س</span>
                </div>
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_start_field') }}</label>
                <input
                  type="date"
                  class="wizard-input"
                  [value]="startDate()"
                  (input)="startDate.set($any($event.target).value)"
                />
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_contract') }}</label>
                <input
                  type="file"
                  class="wizard-input"
                  accept=".pdf,image/png,image/jpeg"
                  (change)="uploadContract($any($event.target).files?.[0])"
                />
                @if (contractFileName()) {
                  <span class="badge badge-success" style="margin-top: 0.35rem; width: fit-content;">✓ {{ contractFileName() }}</span>
                } @else if (editId() && hasContract()) {
                  <span class="badge badge-neutral" style="margin-top: 0.35rem; width: fit-content;">{{ lang.t('company_contract_attached') }}</span>
                }
              </div>
            }

            <!-- ============ STEP 2: schedule ============ -->
            @if (step() === 2) {
              <h3 class="wizard-section-title">{{ lang.t('company_add_installments_button') }}</h3>
              <p class="wizard-hint">{{ lang.t('company_installments_hint') }}</p>

              <div class="wizard-total-card">
                <span class="wizard-total-label">{{ lang.t('company_total_field') }}</span>
                <strong class="wizard-total-value">{{ total().toLocaleString() }}</strong>
                <span class="wizard-total-currency">{{ lang.t('home_sar') }}</span>
              </div>

              <div class="wizard-installments-list">
                <div class="wizard-installments-head">
                  <span>{{ lang.t('company_installments') }}</span>
                  <button type="button" class="btn btn-sm btn-outline-coral" (click)="openAddModal()">+ {{ lang.t('company_add_installments_button') }}</button>
                </div>
                @for (inst of installments(); track $index) {
                  <div class="wizard-inst-row">
                    <span class="wizard-inst-name">{{ installmentDisplayLabel(inst, $index) }}</span>
                    <span class="wizard-inst-amount">{{ inst.amount.toLocaleString() }} {{ lang.t('home_sar') }}</span>
                    <span class="wizard-inst-date">📅 {{ inst.dueDate }}</span>
                    <button
                      type="button"
                      class="wizard-inst-delete"
                      (click)="removeInstallment($index)"
                      [title]="lang.t('company_installment_remove')"
                    >🗑️</button>
                  </div>
                }
                @if (!installments().length) {
                  <p class="wizard-hint" style="text-align: center;">{{ lang.t('company_installments_empty') }}</p>
                }
              </div>

              <div class="wizard-sum-row">
                <span>{{ lang.t('company_sum_total') }}: <strong>{{ installmentsSum().toLocaleString() }}</strong></span>
                <span [class.wizard-sum-bad]="!sumsMatch()">{{ lang.t('company_sum_remaining') }}: <strong>{{ remainingDisplay().toLocaleString() }}</strong></span>
              </div>
              @if (!sumsMatch()) {
                <div class="badge badge-danger" style="padding: 0.4rem 0.8rem;">
                  ⚠️ {{ lang.t('company_sum_error') }}
                </div>
              }

              <button type="button" class="btn btn-outline-coral btn-lg wizard-add-btn" (click)="openAddModal()">
                + {{ lang.t('company_add_installments_button') }}
              </button>
            }

            <!-- ============ STEP 3: approval settings ============ -->
            @if (step() === 3) {
              <h3 class="wizard-section-title">{{ lang.t('company_approval_settings_title') }}</h3>
              <p class="wizard-hint">{{ lang.t('company_approval_info') }}</p>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_approval_send_q') }}</label>
                <input
                  type="number"
                  class="wizard-input"
                  dir="ltr"
                  min="0"
                  max="365"
                  [value]="approvalSend() ?? ''"
                  (input)="approvalSend.set($any($event.target).value === '' ? null : +$any($event.target).value)"
                />
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_approval_response') }}</label>
                <input
                  type="number"
                  class="wizard-input"
                  dir="ltr"
                  min="0"
                  max="365"
                  [value]="approvalResponse() ?? ''"
                  (input)="approvalResponse.set($any($event.target).value === '' ? null : +$any($event.target).value)"
                />
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_approval_notes') }} ({{ lang.t('company_optional') }})</label>
                <textarea
                  class="wizard-textarea"
                  rows="3"
                  [value]="approvalNotes()"
                  (input)="approvalNotes.set($any($event.target).value)"
                  maxlength="200"
                ></textarea>
                <span class="wizard-counter">({{ approvalNotes().length }}/200)</span>
              </div>

              <div class="wizard-info-box">
                {{ lang.t('company_approval_note_box') }}
              </div>
            }

            <!-- ============ STEP 4: penalty ============ -->
            @if (step() === 4) {
              <h3 class="wizard-section-title">{{ lang.t('company_penalty_title') }}</h3>
              <p class="wizard-hint">{{ lang.t('company_penalty_info') }}</p>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_penalty_percent') }}</label>
                <input
                  type="number"
                  class="wizard-input"
                  dir="ltr"
                  min="0"
                  max="100"
                  step="0.01"
                  [value]="penaltyPercent() ?? ''"
                  (input)="penaltyPercent.set($any($event.target).value === '' ? null : +$any($event.target).value)"
                />
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_penalty_grace') }}</label>
                <input
                  type="number"
                  class="wizard-input"
                  dir="ltr"
                  min="0"
                  max="365"
                  [value]="penaltyGrace() ?? ''"
                  (input)="penaltyGrace.set($any($event.target).value === '' ? null : +$any($event.target).value)"
                />
              </div>

              <div class="wizard-field">
                <label class="wizard-label">{{ lang.t('company_penalty_clauses') }}</label>
                <textarea
                  class="wizard-textarea"
                  rows="3"
                  [value]="penaltyClauses()"
                  (input)="penaltyClauses.set($any($event.target).value)"
                  maxlength="200"
                ></textarea>
                <span class="wizard-counter">({{ penaltyClauses().length }}/200)</span>
              </div>
            }

            <!-- ============ STEP 5: review ============ -->
            @if (step() === 5) {
              <h3 class="wizard-section-title">{{ lang.t('company_review_title') }}</h3>
              <p class="wizard-hint">{{ lang.t('company_review_subtitle') }}</p>

              <section class="review-card">
                <h4>{{ lang.t('company_review_details') }}</h4>
                <div class="review-row"><span>{{ lang.t('company_name_field') }}:</span><strong>{{ counterpartyName() }}</strong></div>
                <div class="review-row"><span>{{ lang.t('company_phone_field') }}:</span><strong dir="ltr">{{ counterparty() }}</strong></div>
                <div class="review-row"><span>{{ lang.t('company_title_field') }}:</span><strong>{{ title() }}</strong></div>
                <div class="review-row"><span>{{ lang.t('company_details_field') }}:</span><strong>{{ details() }}</strong></div>
                <div class="review-row"><span>{{ lang.t('company_total_field') }}:</span><strong>{{ total().toLocaleString() }} {{ lang.t('home_sar') }}</strong></div>
                <div class="review-row"><span>{{ lang.t('company_start_field') }}:</span><strong>{{ startDate() }}</strong></div>
                <div class="review-row"><span>{{ lang.t('company_contract') }}:</span><strong>{{ contractFileName() || (hasContract() ? lang.t('company_contract_attached') : lang.t('company_contract_not_attached')) }}</strong></div>
              </section>

              <section class="review-card">
                <h4>{{ lang.t('company_installments') }}</h4>
                @for (inst of installments(); track $index) {
                  <div class="review-row"><span>{{ installmentDisplayLabel(inst, $index) }}</span><strong>{{ inst.amount.toLocaleString() }} {{ lang.t('home_sar') }} · {{ inst.dueDate }}</strong></div>
                }
              </section>

              <section class="review-card">
                <h4>{{ lang.t('company_approval_settings_title') }}</h4>
                <div class="review-row"><span>{{ lang.t('company_approval_send_q') }}:</span><strong>{{ approvalSend() ?? '—' }}</strong></div>
                <div class="review-row"><span>{{ lang.t('company_approval_response') }}:</span><strong>{{ approvalResponse() ?? '—' }}</strong></div>
                @if (approvalNotes()) {
                  <div class="review-row"><span>{{ lang.t('company_approval_notes') }}:</span><strong>{{ approvalNotes() }}</strong></div>
                }
              </section>

              <section class="review-card">
                <h4>{{ lang.t('company_penalty_title') }}</h4>
                <p class="review-text">{{ penaltyPercent() ?? 0 }}% {{ lang.t('company_penalty_of_total') }}</p>
                @if (penaltyClauses()) {
                  <p class="review-text">{{ penaltyClauses() }}</p>
                }
              </section>

              <div class="wizard-review-actions">
                <button type="button" class="btn btn-black btn-lg" style="flex: 1;" [disabled]="isSaving()" (click)="save()">
                  {{ lang.t('company_create') }}
                </button>
                <button type="button" class="btn btn-outline-coral btn-lg" (click)="prev()">
                  {{ lang.t('company_edit_back') }}
                </button>
              </div>
            }

            <!-- Steps 1-4 nav -->
            @if (step() < 5) {
              <div class="wizard-nav-row">
                @if (step() > 1) {
                  <button type="button" class="btn btn-outline-coral btn-lg" (click)="prev()">
                    {{ lang.t('company_prev') }}
                  </button>
                }
                <button
                  type="button"
                  class="btn btn-black btn-lg"
                  style="flex: 1;"
                  [disabled]="!canNext()"
                  (click)="next()"
                >
                  {{ lang.t('company_next') }}
                </button>
              </div>
            }
          </form>
        }
      </main>

      <!-- Add-installment modal (design: amount + due date window) -->
      @if (showAddModal()) {
        <div class="wizard-modal-overlay" (click)="closeAddModal()">
          <div class="wizard-modal" (click)="$event.stopPropagation()">
            <h3>{{ lang.t('company_installment_add_new') }}</h3>
            <div class="wizard-field">
              <label class="wizard-label">{{ lang.t('company_installment_label') }} ({{ lang.t('company_optional') }})</label>
              <input type="text" class="wizard-input" [value]="newLabel()" (input)="newLabel.set($any($event.target).value)" maxlength="50" />
            </div>
            <div class="wizard-field">
              <label class="wizard-label">{{ lang.t('company_installment_amount') }}</label>
              <input type="number" class="wizard-input" dir="ltr" min="0" step="0.01" [value]="newAmount() ?? ''" (input)="newAmount.set($any($event.target).value === '' ? null : +$any($event.target).value)" />
            </div>
            @if (newAmountExceedsRemaining()) {
              <div class="badge badge-danger" style="padding: 0.4rem 0.8rem;">
                ⚠️ {{ lang.t('company_installment_over_remaining') }}
              </div>
            }
            <div class="wizard-field">
              <label class="wizard-label">{{ lang.t('company_installment_due') }}</label>
              <input type="date" class="wizard-input" [value]="newDue()" (input)="newDue.set($any($event.target).value)" />
            </div>
            <div class="wizard-modal-actions">
              <button type="button" class="btn btn-black" style="flex: 1;" [disabled]="!(newAmount() && newAmount()! > 0 && !newAmountExceedsRemaining() && newDue())" (click)="confirmAddInstallment()">
                {{ lang.t('company_installment_add') }}
              </button>
              <button type="button" class="btn btn-outline-coral" (click)="closeAddModal()">
                {{ lang.t('company_installment_cancel') }}
              </button>
            </div>
          </div>
        </div>
      }

      <app-bottom-nav activeNav="company" />
    </div>
  `,
  styles: [`
    .wizard-card {
      display: flex;
      flex-direction: column;
      gap: 1.25rem;
      max-width: 840px;
      margin-inline: auto;
      width: 100%;
    }
    .wizard-stepper {
      display: flex;
      justify-content: space-between;
      list-style: none;
      margin: 0 0 1.5rem;
      padding: 0;
      max-width: 840px;
      margin-inline: auto;
    }
    .wizard-step {
      display: flex;
      flex-direction: column;
      align-items: center;
      gap: 0.35rem;
      flex: 1;
      position: relative;
    }
    .wizard-step:not(:last-child)::after {
      content: '';
      position: absolute;
      top: 20px;
      inset-inline-start: calc(50% + 24px);
      width: calc(100% - 48px);
      height: 2px;
      background: #e5e7eb;
    }
    .wizard-step.done:not(:last-child)::after { background: #22c55e; }
    .wizard-step-dot {
      width: 42px;
      height: 42px;
      border-radius: 50%;
      border: 2px solid #d1d5db;
      background: #fff;
      color: #6b7280;
      font-size: 1.05rem;
      font-weight: 800;
      font-family: inherit;
      cursor: pointer;
      position: relative;
      z-index: 1;
    }
    .wizard-step.current .wizard-step-dot {
      border-color: #eb5757;
      color: #eb5757;
      background: #fef2f2;
    }
    .wizard-step.done .wizard-step-dot {
      border-color: #22c55e;
      background: #22c55e;
      color: #fff;
    }
    .wizard-step-label {
      font-size: 0.75rem;
      font-weight: 700;
      color: #6b7280;
      text-align: center;
    }
    .wizard-step.current .wizard-step-label { color: #eb5757; }
    .wizard-field {
      display: flex;
      flex-direction: column;
      gap: 0.4rem;
    }
    .wizard-label {
      font-size: 0.88rem;
      font-weight: 750;
      color: #374151;
    }
    .wizard-input, .wizard-textarea {
      width: 100%;
      min-height: 46px;
      border: 1px solid #d1d5db;
      border-radius: 12px;
      padding: 0.7rem 0.95rem;
      font-family: inherit;
      font-size: 0.95rem;
      outline: none;
      transition: border-color 0.15s ease, box-shadow 0.15s ease;
      background: #fff;
      &:focus {
        border-color: #eb5757;
        box-shadow: 0 0 0 3px rgba(235, 87, 87, 0.14);
      }
    }
    .wizard-textarea {
      min-height: 90px;
      resize: vertical;
    }
    .wizard-counter {
      font-size: 0.78rem;
      color: #9ca3af;
      text-align: end;
    }
    .wizard-input-suffix-wrap {
      position: relative;
    }
    .wizard-input-with-suffix {
      padding-inline-end: 3.25rem;
    }
    .wizard-input-suffix {
      position: absolute;
      inset-inline-end: 0.95rem;
      top: 50%;
      transform: translateY(-50%);
      color: #6b7280;
      font-size: 0.9rem;
      font-weight: 800;
      pointer-events: none;
    }
    .wizard-lookup-row {
      display: flex;
      gap: 0.5rem;
    }
    .wizard-lookup-row .wizard-input { flex: 1 1 auto; min-width: 0; }
    .lookup-status, .lookup-empty {
      display: block;
      margin-top: 0.5rem;
      font-size: 0.88rem;
      color: #6b7280;
    }
    .lookup-results {
      display: flex;
      flex-direction: column;
      margin-top: 0.5rem;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      background: #fff;
      overflow: hidden;
      max-height: 320px;
      overflow-y: auto;
    }
    .lookup-result {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      width: 100%;
      min-width: 0;
      padding: 0.7rem 0.9rem;
      border: 0;
      border-bottom: 1px solid #f1f5f9;
      background: #fff;
      color: #111827;
      font: inherit;
      text-align: start;
      cursor: pointer;
    }
    .lookup-result:last-child { border-bottom: 0; }
    .lookup-result:hover, .lookup-result:focus-visible { background: #f0fdf4; outline: none; }
    .lookup-avatar {
      flex: 0 0 40px;
      width: 40px;
      height: 40px;
      border-radius: 50%;
      object-fit: cover;
    }
    .lookup-avatar-fallback {
      display: flex;
      align-items: center;
      justify-content: center;
      background: #dcfce7;
      color: #14532d;
      font-weight: 800;
    }
    .lookup-result-main {
      display: flex;
      flex-direction: column;
      gap: 2px;
      min-width: 0;
    }
    .lookup-result-main strong, .lookup-result-main small { overflow-wrap: anywhere; }
    .lookup-result-main small { color: #6b7280; }
    .lookup-result-meta { display: flex; flex-wrap: wrap; gap: 0.25rem 0.75rem; }
    .wizard-section-title {
      font-size: 1.15rem;
      font-weight: 850;
      color: #111827;
      margin: 0;
    }
    .wizard-hint {
      font-size: 0.88rem;
      color: #6b7280;
      line-height: 1.6;
      margin: 0;
    }
    .wizard-total-card {
      background: #111827;
      color: #fff;
      border-radius: 16px;
      padding: 1.25rem;
      text-align: center;
      display: flex;
      flex-direction: column;
      gap: 0.25rem;
    }
    .wizard-total-label { font-size: 0.85rem; color: #d1d5db; }
    .wizard-total-value { font-size: 1.6rem; font-weight: 850; }
    .wizard-total-currency { color: #eb5757; font-weight: 800; }
    .wizard-installments-list {
      border: 1px solid #e5e7eb;
      border-radius: 14px;
      padding: 1rem 1.25rem;
      background: #fff;
    }
    .wizard-installments-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      font-weight: 800;
      color: #111827;
      padding-bottom: 0.75rem;
      border-bottom: 1px solid #f1f5f9;
    }
    .wizard-inst-row {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      padding: 0.75rem 0;
      border-bottom: 1px solid #f1f5f9;
    }
    .wizard-inst-row:last-child { border-bottom: none; }
    .wizard-inst-name { flex: 1; font-weight: 800; color: #111827; }
    .wizard-inst-amount { font-weight: 800; color: #111827; white-space: nowrap; }
    .wizard-inst-date { color: #6b7280; font-size: 0.85rem; white-space: nowrap; }
    .wizard-inst-delete {
      background: none;
      border: none;
      cursor: pointer;
      font-size: 1rem;
      padding: 0.25rem;
    }
    .wizard-sum-row {
      display: flex;
      justify-content: space-between;
      font-size: 0.9rem;
      color: #374151;
    }
    .wizard-sum-bad { color: #b91c1c; }
    .wizard-add-btn { width: 100%; }
    .wizard-info-box {
      background: #dbeafe;
      border: 1px solid #93c5fd;
      color: #1e40af;
      border-radius: 12px;
      padding: 0.9rem 1rem;
      font-size: 0.88rem;
      line-height: 1.6;
    }
    .review-card {
      border: 1px solid #e5e7eb;
      border-radius: 14px;
      padding: 1rem 1.25rem;
      background: #fff;
    }
    .review-card h4 {
      margin: 0 0 0.75rem;
      font-size: 1.02rem;
      font-weight: 850;
      color: #111827;
    }
    .review-row {
      display: flex;
      justify-content: space-between;
      gap: 1rem;
      padding: 0.55rem 0;
      border-bottom: 1px solid #f8fafc;
      font-size: 0.9rem;
    }
    .review-row:last-child { border-bottom: none; }
    .review-row span { color: #9ca3af; }
    .review-row strong { color: #111827; text-align: end; }
    .review-text {
      font-size: 0.88rem;
      color: #4b5563;
      line-height: 1.6;
      margin: 0.25rem 0;
    }
    .wizard-review-actions, .wizard-nav-row {
      display: flex;
      gap: 0.75rem;
      margin-top: 0.5rem;
    }
    .wizard-modal-overlay {
      position: fixed;
      inset: 0;
      background: rgba(17, 24, 39, 0.5);
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 1rem;
      z-index: 100;
    }
    .wizard-modal {
      background: #fff;
      border-radius: 18px;
      padding: 1.5rem;
      width: min(480px, 100%);
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }
    .wizard-modal h3 { margin: 0; font-size: 1.1rem; font-weight: 850; color: #111827; }
    .wizard-modal-actions { display: flex; gap: 0.75rem; }
  `],
})
export class CompanyDealWizardComponent implements OnInit {
  private readonly dealsService = inject(DealsService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly lang = inject(LanguageService);

  protected readonly steps = [
    { n: 1, key: 'company_step_details' },
    { n: 2, key: 'company_step_schedule' },
    { n: 3, key: 'company_step_approval' },
    { n: 4, key: 'company_step_penalty' },
    { n: 5, key: 'company_step_review' },
  ];

  protected readonly isLoading = signal(false);
  protected readonly isSaving = signal(false);
  protected readonly error = signal('');
  protected readonly step = signal(1);
  protected readonly editId = signal<number | null>(null);
  // Id of the deal this wizard created in this session. Set once create
  // succeeds; a later save retries the SUBMIT only, never a second create.
  protected readonly createdDealId = signal<number | null>(null);
  protected readonly hasContract = signal(false);
  protected readonly counterpartyName = signal('');
  protected readonly counterparty = signal('');
  protected readonly counterpartyPreview = signal<Counterparty | null>(null);
  protected readonly counterpartyResults = signal<Counterparty[]>([]);
  protected readonly lookupSearchDone = signal(false);
  protected readonly isLookingUp = signal(false);
  protected readonly lookupError = signal(false);
  private readonly destroyRef = inject(DestroyRef);
  private readonly counterpartySearchRequests = new Subject<{ q: string; immediate: boolean }>();
  protected readonly title = signal('');
  protected readonly details = signal('');
  protected readonly total = signal(0);
  protected readonly startDate = signal('');
  protected readonly contractFileId = signal<string | null>(null);
  protected readonly contractFileName = signal('');
  protected readonly approvalSend = signal<number | null>(null);
  protected readonly approvalResponse = signal<number | null>(null);
  protected readonly approvalNotes = signal('');
  protected readonly penaltyPercent = signal<number | null>(null);
  protected readonly penaltyGrace = signal<number | null>(null);
  protected readonly penaltyClauses = signal('');
  protected readonly installments = signal<CompanyInstallmentInput[]>([]);
  protected readonly showAddModal = signal(false);
  protected readonly newLabel = signal('');
  protected readonly newAmount = signal<number | null>(null);
  protected readonly newDue = signal('');

  constructor() {
    // Live company-counterparty search: typing is debounced, the lookup
    // button is immediate, and switchMap cancels a slower earlier request
    // so stale results can never overwrite newer ones. The endpoint
    // returns a list; nothing is auto-selected. Edit mode never searches
    // (the field is readonly there and lookup() guards on editId).
    merge(
      this.counterpartySearchRequests.pipe(filter((r) => !r.immediate), debounceTime(300)),
      this.counterpartySearchRequests.pipe(filter((r) => r.immediate)),
    )
      .pipe(
        map((r) => r.q.trim()),
        switchMap((q) => {
          if (q.length < 2 || this.editId()) return of(null);
          this.isLookingUp.set(true);
          return this.dealsService.lookupSeller(q, true).pipe(
            map((response) => ({ response })),
            catchError(() => of({ response: null })),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.isLookingUp.set(false);
        if (!result) {
          this.counterpartyResults.set([]);
          this.lookupSearchDone.set(false);
          return;
        }
        if (!result.response?.success || !result.response.data) {
          this.counterpartyResults.set([]);
          this.lookupSearchDone.set(false);
          this.lookupError.set(true);
          return;
        }
        this.counterpartyResults.set(result.response.data);
        this.lookupSearchDone.set(true);
      });
  }

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    const id = this.route.snapshot.paramMap.get('id');
    if (id) {
      this.editId.set(Number(id));
      this.isLoading.set(true);
      this.dealsService.getCompanyDeal(Number(id)).subscribe({
        next: (res) => {
          const d = res.data;
          if (d) {
            this.counterpartyName.set(d.counterpartyName);
            this.counterparty.set(d.counterpartyPhone ?? '');
            this.hasContract.set(d.hasContract);
            this.title.set(d.title);
            this.details.set(d.details);
            this.total.set(d.totalAmount);
            this.startDate.set(d.startDate);
            this.approvalSend.set(d.approvalSendDaysBefore);
            this.approvalResponse.set(d.approvalResponseDays);
            this.approvalNotes.set(d.approvalNotes ?? '');
            this.penaltyPercent.set(d.penaltyPercent);
            this.penaltyGrace.set(d.penaltyGraceDays);
            this.penaltyClauses.set(d.penaltyClauses ?? '');
            this.installments.set(d.installments.map((i) => ({ label: i.label, amount: i.amount, dueDate: i.dueDate })));
          }
          this.isLoading.set(false);
        },
        error: () => this.isLoading.set(false),
      });
    } else {
      // Create mode: grace defaults to 30 days (still editable on step 4).
      this.penaltyGrace.set(30);
      const fromProduct = (history.state as {
        fromProduct?: { sellerCode: string; name: string; description: string | null; price: number };
      }).fromProduct;
      if (fromProduct) {
        this.counterparty.set(fromProduct.sellerCode);
        this.title.set(fromProduct.name);
        this.details.set((fromProduct.description ?? '').slice(0, 200));
        this.total.set(fromProduct.price);
      }
    }
  }

  protected installmentsSum(): number {
    return this.installments().reduce((acc, i) => acc + (i.amount || 0), 0);
  }

  protected remaining(): number {
    return Math.round((this.total() - this.installmentsSum()) * 100) / 100;
  }

  /**
   * Remaining shown on screen. Never negative: when the installments
   * already add up to (or past) the total, the screen shows 0.
   * sumsMatch() still uses the raw remaining(), so an over-sum stays invalid
   * and Next stays blocked until the sum equals the total exactly.
   */
  protected remainingDisplay(): number {
    return Math.max(0, this.remaining());
  }

  protected sumsMatch(): boolean {
    return this.installments().length > 0 && this.remaining() === 0;
  }

  protected step1Valid(): boolean {
    return !!this.counterpartyName().trim() && !!this.counterparty().trim()
      && !!this.title().trim() && !!this.details().trim()
      && this.total() > 0 && !!this.startDate();
  }

  protected step2Valid(): boolean {
    return this.installments().length > 0
      && this.installments().every((i) => i.amount > 0 && !!i.dueDate)
      && this.sumsMatch();
  }

  protected canNext(): boolean {
    if (this.step() === 1) return this.step1Valid();
    if (this.step() === 2) return this.step2Valid();
    return true;
  }

  protected next(): void {
    if (this.step() < 5 && this.canNext()) this.step.set(this.step() + 1);
  }

  protected prev(): void {
    if (this.step() > 1) this.step.set(this.step() - 1);
  }

  protected goToStep(n: number): void {
    if (n < this.step()) this.step.set(n);
  }

  protected installmentDisplayLabel(inst: CompanyInstallmentInput, index: number): string {
    if (inst.label?.trim()) return inst.label;
    const ordinals = this.lang.isAr()
      ? ['الأولى', 'الثانية', 'الثالثة', 'الرابعة', 'الخامسة', 'السادسة', 'السابعة', 'الثامنة', 'التاسعة', 'العاشرة']
      : [];
    return this.lang.isAr()
      ? `الدفعة ${ordinals[index] ?? (index + 1)}`
      : `Installment ${index + 1}`;
  }

  protected onCounterpartyInput(value: string): void {
    this.counterparty.set(value);
    // Typing after a selection clears it and searches again.
    this.counterpartyPreview.set(null);
    this.lookupError.set(false);
    if (value.trim().length < 2) {
      this.counterpartyResults.set([]);
      this.lookupSearchDone.set(false);
    }
    this.counterpartySearchRequests.next({ q: value, immediate: false });
  }

  protected lookup(): void {
    const q = this.counterparty().trim();
    if (q.length < 2 || this.editId()) return;
    this.counterpartyPreview.set(null);
    this.lookupError.set(false);
    this.counterpartySearchRequests.next({ q, immediate: true });
  }

  protected selectCounterparty(selected: Counterparty): void {
    this.counterparty.set(selected.code);
    this.counterpartyPreview.set(selected);
    this.counterpartyResults.set([]);
    this.lookupSearchDone.set(false);
    this.lookupError.set(false);
    // Fill the company-name field from the selection only when it is
    // empty; a name the user already typed is never overwritten.
    if (!this.counterpartyName().trim()) this.counterpartyName.set(selected.name);
  }

  protected uploadContract(file: File | undefined): void {
    if (!file) return;
    this.dealsService.uploadContractFile(file).subscribe({
      next: (res) => {
        if (res.data?.fileId) {
          this.contractFileId.set(res.data.fileId);
          this.contractFileName.set(file.name);
          this.hasContract.set(true);
        }
      },
      error: () => this.error.set(this.lang.t('company_error')),
    });
  }

  protected openAddModal(): void {
    this.newLabel.set('');
    this.newAmount.set(null);
    this.newDue.set('');
    this.showAddModal.set(true);
  }

  protected closeAddModal(): void {
    this.showAddModal.set(false);
  }

  /** True when the typed amount is more than what is still left of the total. */
  protected newAmountExceedsRemaining(): boolean {
    const amount = this.newAmount();
    return amount !== null && amount > this.remaining();
  }

  protected confirmAddInstallment(): void {
    const amount = this.newAmount();
    const due = this.newDue();
    if (!amount || amount <= 0 || amount > this.remaining() || !due) return;
    this.installments.set([
      ...this.installments(),
      { label: this.newLabel().trim() || null, amount, dueDate: due },
    ]);
    this.showAddModal.set(false);
  }

  protected removeInstallment(index: number): void {
    this.installments.set(this.installments().filter((_, i) => i !== index));
  }

  protected save(): void {
    this.error.set('');
    this.isSaving.set(true);
    const request: CreateCompanyDealRequest = {
      counterpartyPhoneOrCode: this.counterparty().trim(),
      counterpartyName: this.counterpartyName().trim() || null,
      title: this.title().trim(),
      details: this.details().trim(),
      totalAmount: this.total(),
      startDate: this.startDate(),
      contractFilePublicId: this.contractFileId(),
      approvalSendDaysBefore: this.approvalSend(),
      approvalResponseDays: this.approvalResponse(),
      approvalNotes: this.approvalNotes().trim() || null,
      penaltyPercent: this.penaltyPercent(),
      penaltyGraceDays: this.penaltyGrace(),
      penaltyClauses: this.penaltyClauses().trim() || null,
      wizardStep: 0,
      installments: this.installments(),
    };
    const editId = this.editId();
    if (editId !== null) {
      // Edit: update only, then back to the deal detail.
      this.dealsService.updateCompanyDeal(editId, request).subscribe({
        next: (res) => {
          this.isSaving.set(false);
          const id = res.data?.id ?? editId;
          if (!id) return;
          void this.router.navigate(['/company-deals', id]);
        },
        error: () => {
          this.isSaving.set(false);
          this.error.set(this.lang.t('company_error'));
        },
      });
      return;
    }

    // Create: if a previous save already created the deal but the submit
    // failed, retry the SUBMIT only — never create a second deal.
    const createdId = this.createdDealId();
    if (createdId !== null) {
      this.submitCreated(createdId);
      return;
    }

    this.dealsService.createCompanyDeal(request).subscribe({
      next: (res) => {
        const id = res.data?.id;
        if (!id) {
          this.isSaving.set(false);
          this.error.set(this.lang.t('company_error'));
          return;
        }
        this.createdDealId.set(id);
        this.submitCreated(id);
      },
      error: () => {
        this.isSaving.set(false);
        this.error.set(this.lang.t('company_error'));
      },
    });
  }

  /**
   * Second half of create: submit the just-created deal so it becomes
   * Pending and the counterparty is notified, then show the success screen.
   * A submit can only fail on a network/auth error — validation cannot fail
   * right after a successful create — so on failure we stay on the wizard
   * with the error shown; saving again retries this submit only.
   */
  private submitCreated(id: number): void {
    this.dealsService.submitCompanyDeal(id).subscribe({
      next: () => {
        this.isSaving.set(false);
        void this.router.navigate(['/company-deals/success', id]);
      },
      error: () => {
        this.isSaving.set(false);
        this.error.set(this.lang.t('company_error'));
      },
    });
  }
}
