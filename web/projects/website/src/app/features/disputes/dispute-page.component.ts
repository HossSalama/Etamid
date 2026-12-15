import { Component, OnInit, inject, signal } from '@angular/core';
import { forkJoin } from 'rxjs';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  DealsService,
  DisputeDetail,
} from '../../core/services/deals.service';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/services/language.service';
import { AppHeaderComponent } from '../../core/components/app-header/app-header.component';
import { BottomNavComponent } from '../../core/components/bottom-nav/bottom-nav.component';

/**
 * The dispute page for the two parties of a deal.
 */
@Component({
  selector: 'app-dispute-page',
  standalone: true,
  imports: [RouterLink, AppHeaderComponent, BottomNavComponent],
  template: `
    <div class="app-screen dispute-page">
      <app-header
        [title]="lang.t('dispute_title')"
        [subtitle]="dispute() ? (dispute()!.number + ' · ' + dispute()!.dealTitle) : ''"
        [badge]="dispute()?.statusText ?? ''"
        [badgeType]="dispute()?.status === 'closed' ? 'success' : 'warning'"
        backUrl="/home?tab=deals"
      />

      <main class="app-page-shell" style="max-width: 840px;">
        @if (isLoading()) {
          <div class="app-card text-center" style="padding: 2.5rem; text-align: center;">
            <p>{{ lang.t('dispute_loading') }}</p>
          </div>
        } @else if (!dispute()) {
          <div class="app-card text-center" style="padding: 2.5rem; text-align: center;">
            <p>{{ lang.t('dispute_not_found') }}</p>
            <a routerLink="/home" class="btn btn-outline-coral" style="margin-top: 1rem;">{{ lang.t('back') }}</a>
          </div>
        } @else if (dispute()!.role === 'seller') {
          <!-- Seller: the notice + what the dispute is about (reason + details).
               No thread, no composer, no attachments, no actions. -->
          <section class="app-card dispute-card">
            <h2 class="card-title">💬 {{ lang.t('dispute_title') }}</h2>
            <p class="dispute-text">{{ lang.t('dispute_seller_notice') }}</p>
            <div class="dispute-meta-grid">
              <div class="meta-item">
                <span class="meta-label">{{ lang.t('dispute_reason') }}</span>
                <strong class="meta-value">{{ lang.isAr() ? dispute()!.reasonNameAr : dispute()!.reasonNameEn }}</strong>
              </div>
            </div>
            <div class="dispute-details-box">
              <span class="meta-label">{{ lang.t('dispute_details') }}:</span>
              <p class="dispute-text">{{ dispute()!.details }}</p>
            </div>
          </section>
        } @else {
          <!-- Dispute Overview Card -->
          <section class="app-card dispute-card">
            <div class="dispute-meta-grid">
              <div class="meta-item">
                <span class="meta-label">{{ lang.t('dispute_deal') }}</span>
                <strong class="meta-value">{{ dispute()!.dealTitle }} · {{ dispute()!.dealAmount }} {{ dispute()!.dealCurrency }}</strong>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ lang.t('dispute_reason') }}</span>
                <strong class="meta-value">{{ lang.isAr() ? dispute()!.reasonNameAr : dispute()!.reasonNameEn }}</strong>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ lang.t('dispute_opened_by') }}</span>
                <strong class="meta-value">{{ dispute()!.openedByName }}</strong>
              </div>
              <div class="meta-item">
                <span class="meta-label">{{ lang.t('dispute_against') }}</span>
                <strong class="meta-value">{{ dispute()!.againstName }}</strong>
              </div>
            </div>

            <div class="dispute-details-box">
              <span class="meta-label">{{ lang.t('dispute_details') }}:</span>
              <p class="dispute-text">{{ dispute()!.details }}</p>
            </div>

            @if (dispute()!.status === 'awaiting_info' && dispute()!.infoDeadlineAt) {
              <div class="badge badge-warning" style="padding: 0.5rem 0.8rem; font-size: 0.85rem; width: fit-content;">
                ⏳ {{ lang.t('dispute_info_deadline') }}: {{ formatDate(dispute()!.infoDeadlineAt) }}
              </div>
            }

            @if (dispute()!.status === 'closed' || dispute()!.status === 'resolved_buyer' || dispute()!.status === 'resolved_seller') {
              <div class="dispute-decision-box">
                <strong>⚖️ {{ lang.t('dispute_decision') }}:</strong>
                <span>{{ dispute()!.statusText }}</span>
                @if (dispute()!.resolutionNote) {
                  <p class="decision-note">{{ dispute()!.resolutionNote }}</p>
                }
              </div>
            }

            @if (dispute()!.availableActions.includes('close_dispute')) {
              <button
                type="button"
                class="btn btn-outline-coral"
                style="width: fit-content;"
                (click)="closeDispute()"
                [disabled]="isClosing()"
              >
                {{ lang.t('dispute_close') }}
              </button>
            }
          </section>

          <section class="app-card dispute-card">
            <h2 class="card-title">{{ lang.t('dispute_attachments') }}</h2>
            @if (!buyerAttachments().length) {
              <p style="color: #6b7280; font-size: 0.9rem;">{{ lang.t('dispute_no_attachments') }}</p>
            } @else {
              <div class="files-list">
                @for (attachment of buyerAttachments(); track attachment.id) {
                  <span class="attachment-chip">📎
                    @if (attachment.fileUrl) { <a [href]="attachment.fileUrl" target="_blank" rel="noopener">{{ attachment.fileName }} ↗</a> }
                    @else { <span>{{ attachment.fileName }}</span> }
                    <small>{{ formatDate(attachment.createdAt) }}</small>
                  </span>
                }
              </div>
            }
            @if (canUploadAttachments()) {
              <div class="dispute-upload">
                <label class="btn btn-black file-attach-label">
                  {{ isUploading() ? lang.t('dispute_uploading_files') : lang.t('dispute_upload_files') }}
                  <input type="file" accept="image/*,.pdf" multiple class="visually-hidden" [disabled]="isUploading()" (change)="onAttachmentsSelected($event)" />
                </label>
                <small>{{ lang.t('dispute_upload_files_hint') }}</small>
              </div>
            }
          </section>

          <section class="app-card dispute-card">
            <h2 class="card-title">{{ lang.t('dispute_admin_reply') }}</h2>
            @if (adminReply(); as reply) {
              <div class="dispute-message-head">
                <strong class="sender-name">{{ reply.adminName || lang.t('dispute_sender_admin') }}</strong>
                <small class="message-time">{{ formatDate(reply.createdAt) }}</small>
              </div>
              @if (reply.adminReply) { <p class="dispute-message-body">{{ reply.adminReply }}</p> }
              @if (reply.fileUrl) {
                <div class="attachment-chip">📎 <a [href]="reply.fileUrl" target="_blank" rel="noopener">{{ reply.fileName || lang.t('support_requests_attachment') }} ↗</a></div>
              }
            } @else {
              <p style="color: #6b7280; font-size: 0.9rem;">{{ lang.t('dispute_no_admin_reply') }}</p>
            }
          </section>

          @if (error()) {
            <div class="badge badge-danger" style="width: 100%; padding: 0.6rem 0.8rem;">
              ⚠️ {{ error() }}
            </div>
          }
        }
      </main>

      <app-bottom-nav activeNav="deals" />
    </div>
  `,
  styles: [`
    .dispute-card {
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }
    .card-title {
      font-size: 1.15rem;
      font-weight: 850;
      color: #111827;
      margin: 0;
    }
    .dispute-meta-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
      gap: 0.75rem;
    }
    .meta-item {
      display: flex;
      flex-direction: column;
      gap: 0.2rem;
    }
    .meta-label {
      font-size: 0.82rem;
      color: #6b7280;
      font-weight: 600;
    }
    .meta-value {
      font-size: 0.95rem;
      color: #111827;
    }
    .dispute-details-box {
      background: #f9fafb;
      border: 1px solid #e5e7eb;
      border-radius: 12px;
      padding: 0.85rem 1rem;
    }
    .dispute-text {
      color: #374151;
      font-size: 0.9rem;
      line-height: 1.5;
      margin: 0.25rem 0 0;
    }
    .dispute-decision-box {
      background: #ecfdf5;
      border: 1px solid #a7f3d0;
      color: #065f46;
      border-radius: 12px;
      padding: 0.85rem 1rem;
      font-size: 0.92rem;
    }
    .decision-note {
      margin: 0.35rem 0 0;
      font-size: 0.85rem;
    }
    .files-list { display:flex; flex-wrap:wrap; gap:0.5rem; }
    .dispute-upload { display:flex; flex-direction:column; gap:0.5rem; align-items:flex-start; }
    .messages-list {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
    }
    .dispute-message-item {
      border: 1px solid #f1f5f9;
      background: #fafafa;
      border-radius: 12px;
      padding: 0.85rem 1rem;
    }
    .dispute-message-head {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      margin-bottom: 0.35rem;
      flex-wrap: wrap;
    }
    .sender-name {
      font-size: 0.9rem;
      color: #111827;
    }
    .message-time {
      color: #9ca3af;
      font-size: 0.76rem;
      margin-inline-start: auto;
    }
    .dispute-message-body {
      color: #374151;
      font-size: 0.9rem;
      line-height: 1.5;
      margin: 0;
      white-space: pre-wrap;
    }
    .attachment-chip {
      display: inline-flex;
      align-items: center;
      gap: 0.35rem;
      background: #fff;
      border: 1px solid #e5e7eb;
      border-radius: 8px;
      padding: 0.25rem 0.6rem;
      font-size: 0.8rem;
      margin-top: 0.5rem;
      color: #eb5757;
      a { color: inherit; font-weight: 700; }
    }
    .dispute-send-box {
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
      margin-top: 0.5rem;
      padding-top: 0.75rem;
      border-top: 1px solid #f1f5f9;
    }
    .dispute-textarea {
      width: 100%;
      border: 1px solid #d1d5db;
      border-radius: 12px;
      padding: 0.7rem 0.95rem;
      font-family: inherit;
      outline: none;
      resize: vertical;
      &:focus {
        border-color: #eb5757;
        box-shadow: 0 0 0 3px rgba(235, 87, 87, 0.14);
      }
    }
    .dispute-send-actions {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      justify-content: flex-end;
    }
    .file-attach-label {
      cursor: pointer;
      position: relative;
    }
    .visually-hidden {
      position: absolute;
      width: 1px;
      height: 1px;
      padding: 0;
      margin: -1px;
      overflow: hidden;
      clip: rect(0, 0, 0, 0);
      border: 0;
    }
    .dispute-actions-row {
      display: flex;
      gap: 0.65rem;
      margin-top: 0.75rem;
    }
    .form-select, .form-input {
      width: 100%;
      padding: 0.65rem 0.85rem;
      border: 1px solid #d1d5db;
      border-radius: 10px;
      font-family: inherit;
      outline: none;
    }
  `],
})
export class DisputePageComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  private readonly dealsApi = inject(DealsService);
  readonly lang = inject(LanguageService);

  readonly dispute = signal<DisputeDetail | null>(null);
  readonly isLoading = signal(true);
  readonly isUploading = signal(false);
  readonly isClosing = signal(false);
  readonly error = signal<string | null>(null);


  private dealId = 0;

  ngOnInit(): void {
    if (!this.auth.isAuthenticated()) {
      void this.router.navigate(['/auth/login']);
      return;
    }
    const id = Number(this.route.snapshot.paramMap.get('id'));
    if (!Number.isFinite(id) || id <= 0) {
      void this.router.navigate(['/home']);
      return;
    }
    this.dealId = id;
    this.load();
  }

  load(): void {
    this.dealsApi.getDispute(this.dealId).subscribe({
      next: (response) => {
        this.isLoading.set(false);
        if (!response.success || !response.data) {
          this.dispute.set(null);
          return;
        }
        this.dispute.set(response.data);
      },
      error: () => {
        this.isLoading.set(false);
        this.dispute.set(null);
      },
    });
  }

  buyerAttachments() {
    const dispute = this.dispute();
    if (!dispute) return [];
    const adminAttachmentIds = new Set(dispute.messages
      .filter((m) => m.senderType === 'admin' && !m.isInternalNote)
      .flatMap((m) => m.attachments.map((a) => a.id)));
    const all = [...dispute.attachments,
      ...dispute.messages.filter((m) => m.senderType !== 'admin').flatMap((m) => m.attachments)];
    return [...new Map(all.filter((a) => !adminAttachmentIds.has(a.id)).map((a) => [a.id, a])).values()]
      .sort((a, b) => a.createdAt.localeCompare(b.createdAt) || a.id - b.id);
  }

  adminReply() {
    const visible = [...(this.dispute()?.messages ?? [])]
      .filter((m) => m.senderType === 'admin' && !m.isInternalNote)
      .sort((a, b) => b.createdAt.localeCompare(a.createdAt) || b.id - a.id);
    if (!visible.length) return null;
    const latest = visible[0];
    const textMessage = visible.find((m) => !!m.message?.trim());
    const file = visible.find((m) => m.attachments.length > 0)?.attachments[0] ?? null;
    return {
      adminReply: textMessage?.message ?? '',
      adminName: (textMessage ?? latest).senderName,
      fileUrl: file?.fileUrl ?? null,
      fileName: file?.fileName ?? null,
      createdAt: latest.createdAt,
    };
  }

  canUploadAttachments(): boolean {
    const dispute = this.dispute();
    return !!dispute && dispute.role === 'buyer' && dispute.status === 'awaiting_info';
  }

  onAttachmentsSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []).slice(0, 5);
    input.value = '';
    if (!files.length || !this.canUploadAttachments() || this.isUploading()) return;
    this.isUploading.set(true);
    this.error.set(null);
    forkJoin(files.map((file) => this.dealsApi.uploadDisputeFile(file))).subscribe({
      next: (uploads) => {
        const fileIds = uploads.map((res) => res.success ? res.data?.fileId : null).filter((id): id is string => !!id);
        if (fileIds.length !== files.length) {
          this.isUploading.set(false);
          this.error.set('dispute_error');
          return;
        }
        forkJoin(fileIds.map((fileId) => this.dealsApi.addDisputeAttachment(this.dealId, fileId))).subscribe({
          next: (results) => {
            this.isUploading.set(false);
            if (results.every((res) => res.success)) this.load();
            else this.error.set('dispute_error');
          },
          error: (err: unknown) => { this.isUploading.set(false); this.error.set(this.errorKey(err)); },
        });
      },
      error: (err: unknown) => { this.isUploading.set(false); this.error.set(this.errorKey(err)); },
    });
  }

  /** The parties agreed between themselves: the buyer closes the dispute and
   *  the deal continues as it was (13 Dec 2026). */
  closeDispute(): void {
    if (this.isClosing() || !globalThis.confirm(this.lang.t('dispute_close_confirm'))) return;
    this.isClosing.set(true);
    this.error.set(null);
    this.dealsApi.closeDispute(this.dealId).subscribe({
      next: (response) => {
        this.isClosing.set(false);
        if (!response.success || !response.data) {
          this.error.set(this.errorKey(response));
          return;
        }
        this.dispute.set(response.data);
      },
      error: (err: unknown) => {
        this.isClosing.set(false);
        this.error.set(this.errorKey(err));
      },
    });
  }

  formatDate(isoString: string | null | undefined): string {
    if (!isoString) return '';
    try {
      const date = new Date(isoString);
      return date.toLocaleDateString(this.lang.isAr() ? 'ar-SA' : 'en-US', {
        year: 'numeric',
        month: 'short',
        day: 'numeric',
        hour: '2-digit',
        minute: '2-digit',
      });
    } catch {
      return isoString;
    }
  }

  private errorKey(error: unknown): string {
    const envelope = error as { error?: { errors?: Array<{ code?: string }> }; errors?: Array<{ code?: string }> };
    const code = envelope?.error?.errors?.[0]?.code ?? envelope?.errors?.[0]?.code;
    return code ?? 'dispute_error';
  }
}
