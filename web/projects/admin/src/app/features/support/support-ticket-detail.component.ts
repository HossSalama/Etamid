import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { forkJoin } from 'rxjs';
import { AdminApiService } from '../../core/services/admin-api.service';
import { AdminAuthService } from '../../core/services/admin-auth.service';
import { AdminLanguageService } from '../../core/services/admin-language.service';
import { SupportTicketDetail } from '../../core/models/admin.models';

@Component({
  selector: 'app-support-ticket-detail',
  imports: [FormsModule],
  templateUrl: './support-ticket-detail.component.html',
  styleUrl: './support-ticket-detail.component.scss',
})
export class SupportTicketDetailComponent implements OnInit {
  protected readonly api  = inject(AdminApiService);
  protected readonly auth = inject(AdminAuthService);
  protected readonly lang = inject(AdminLanguageService);
  private readonly route  = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected ticket       = signal<SupportTicketDetail | null>(null);
  protected loading      = signal(true);
  protected error        = signal('');

  // Reply to the user (max 1000 chars; the API refuses closed tickets).
  protected replyText      = signal('');
  protected replyLoading   = signal(false);
  protected replyError     = signal('');

  // Close the ticket — admin only. The user has no close action anywhere:
  // no button on the website and no user close endpoint.
  protected showCloseConfirm = signal(false);
  protected closeLoading = signal(false);
  protected closeError   = signal('');

  // admin.support.manage gates both operator actions (reply + close).
  protected readonly canOperate = this.auth.hasPermission('admin.support.manage');
  protected readonly canOperateDispute = this.auth.hasPermission('admin.disputes.decide');

  // Existing dispute actions, reused inside a dispute support ticket.
  protected reqNote = signal('');
  protected reqDeadline = signal(7);
  protected reqLoading = signal(false);
  protected reqError = signal('');
  protected sendDocsFiles = signal<File[]>([]);
  protected sendDocsLoading = signal(false);
  protected sendDocsError = signal('');
  protected decideChoice = signal<'refunded' | 'inspection' | null>(null);
  protected decideNote = signal('');
  protected decideLoading = signal(false);
  protected decideError = signal('');

  ngOnInit(): void {
    const id = Number(this.route.snapshot.paramMap.get('id'));
    if (!id) { this.router.navigate(['/support/tickets']); return; }
    this.load(id);
  }

  protected load(id?: number): void {
    const targetId = id ?? (this.ticket()?.id ?? 0);
    this.loading.set(true);
    this.api.getSupportTicket(targetId).subscribe({
      next: (res) => {
        this.loading.set(false);
        if (res.success) {
          if (res.data) this.ticket.set(res.data);
          else this.error.set(this.lang.t('not_found'));
        } else {
          this.error.set(res.message);
        }
      },
      error: (err: HttpErrorResponse) => {
        this.loading.set(false);
        this.error.set(err.error?.message ?? this.lang.t('error_generic'));
      },
    });
  }

  protected submitReply(): void {
    if (this.replyLoading() || !this.replyText().trim() || this.ticket()?.isDispute || this.ticket()?.reply) return;
    this.replyLoading.set(true); this.replyError.set('');
    this.api.postSupportTicketMessage(this.ticket()!.id, { message: this.replyText().trim() }).subscribe({
      next: (res) => {
        this.replyLoading.set(false);
        if (res.success) { this.replyText.set(''); this.load(); }
        else this.replyError.set(res.message ?? this.lang.t('error_generic'));
      },
      error: (err: HttpErrorResponse) => { this.replyLoading.set(false); this.replyError.set(err.error?.message ?? this.lang.t('error_generic')); },
    });
  }

  protected openCloseConfirm(): void { this.showCloseConfirm.set(true); this.closeError.set(''); }
  protected cancelClose(): void { this.showCloseConfirm.set(false); this.closeLoading.set(false); }

  protected submitClose(): void {
    if (this.closeLoading()) return;
    this.closeLoading.set(true); this.closeError.set('');
    this.api.closeSupportTicket(this.ticket()!.id).subscribe({
      next: (res) => {
        this.closeLoading.set(false);
        if (res.success) { if (res.data) this.ticket.set(res.data); this.cancelClose(); }
        else this.closeError.set(res.message ?? this.lang.t('error_generic'));
      },
      error: (err: HttpErrorResponse) => { this.closeLoading.set(false); this.closeError.set(err.error?.message ?? this.lang.t('error_generic')); },
    });
  }

  protected canUseDisputeActions(): boolean {
    const ticket = this.ticket();
    return this.canOperateDispute
      && !!ticket
      && ticket.status === 'open'
      && ticket.isDispute
      && !!ticket.disputeDetails
      && (ticket.disputeDetails.status === 'under_review'
        || ticket.disputeDetails.status === 'awaiting_info');
  }

  protected submitRequestInfo(): void {
    const ticket = this.ticket();
    if (!ticket?.disputeDetails || ticket.reply || this.reqLoading() || !this.reqDeadline()) return;
    this.reqLoading.set(true);
    this.reqError.set('');
    this.api.requestDisputeInfo(ticket.disputeDetails.id, {
      note: this.reqNote().trim() || undefined,
      deadlineDays: this.reqDeadline(),
    }).subscribe({
      next: (res) => {
        this.reqLoading.set(false);
        if (res.success) { this.reqNote.set(''); this.load(ticket.id); }
        else this.reqError.set(res.message ?? this.lang.t('error_generic'));
      },
      error: (err: HttpErrorResponse) => {
        this.reqLoading.set(false);
        this.reqError.set(err.error?.message ?? this.lang.t('error_generic'));
      },
    });
  }

  protected onSendDocsFiles(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.sendDocsFiles.set(Array.from(target.files ?? []).slice(0, 5));
  }

  protected submitSendDocs(): void {
    const ticket = this.ticket();
    const files = this.sendDocsFiles();
    if (!ticket?.disputeDetails || this.sendDocsLoading() || !files.length) return;
    this.sendDocsLoading.set(true);
    this.sendDocsError.set('');
    forkJoin(files.map((file) => this.api.uploadDisputeFile(file))).subscribe({
      next: (uploads) => {
        const fileIds = uploads
          .map((res) => (res.success ? res.data?.fileId : null))
          .filter((id): id is string => !!id);
        if (fileIds.length !== files.length) {
          this.sendDocsLoading.set(false);
          this.sendDocsError.set(this.lang.t('error_generic'));
          return;
        }
        this.api.sendDisputeDocuments(ticket.disputeDetails!.id, { filePublicIds: fileIds }).subscribe({
          next: (res) => {
            this.sendDocsLoading.set(false);
            if (res.success) { this.sendDocsFiles.set([]); this.load(ticket.id); }
            else this.sendDocsError.set(res.message ?? this.lang.t('error_generic'));
          },
          error: (err: HttpErrorResponse) => {
            this.sendDocsLoading.set(false);
            this.sendDocsError.set(err.error?.message ?? this.lang.t('error_generic'));
          },
        });
      },
      error: (err: HttpErrorResponse) => {
        this.sendDocsLoading.set(false);
        this.sendDocsError.set(err.error?.message ?? this.lang.t('error_generic'));
      },
    });
  }


  protected openDecide(choice: 'refunded' | 'inspection'): void {
    this.decideChoice.set(choice); this.decideNote.set(''); this.decideError.set('');
  }
  protected closeDecide(): void { this.decideChoice.set(null); this.decideLoading.set(false); }
  protected submitDecide(): void {
    const ticket = this.ticket(); const choice = this.decideChoice();
    if (!ticket?.disputeDetails || this.decideLoading() || !choice) return;
    this.decideLoading.set(true); this.decideError.set('');
    this.api.decideDispute(ticket.disputeDetails.id, { decision: choice, note: this.decideNote().trim() || undefined }).subscribe({
      next: (res) => { this.decideLoading.set(false); if (res.success) { this.closeDecide(); this.load(ticket.id); } else this.decideError.set(res.message ?? this.lang.t('error_generic')); },
      error: (err: HttpErrorResponse) => { this.decideLoading.set(false); this.decideError.set(err.error?.message ?? this.lang.t('error_generic')); },
    });
  }

  protected back(): void { this.router.navigate(['/support/tickets']); }

  protected isClosed(): boolean {
    return this.ticket()?.status === 'closed';
  }

  protected statusBadge(status: string, isDispute = false): string {
    if (status === 'closed') return 'badge badge-neutral';
    return isDispute ? 'badge badge-info' : 'badge badge-warning';
  }

  protected resolutionLabel(resolution: string): string {
    switch (resolution) {
      case 'refund_buyer': return this.lang.t('dis_res_refund');
      case 'release_seller': return this.lang.t('dis_res_release');
      case 'partial': return this.lang.t('dis_res_partial');
      default: return resolution;
    }
  }

  protected formatFileSize(sizeBytes: number): string {
    if (sizeBytes < 1024) return `${sizeBytes} B`;
    if (sizeBytes < 1024 * 1024) return `${(sizeBytes / 1024).toFixed(1)} KB`;
    return `${(sizeBytes / (1024 * 1024)).toFixed(1)} MB`;
  }
  protected formatDate(dt: string | null | undefined): string {
    if (!dt) return '—';
    return new Date(dt).toLocaleString(this.lang.currentLang() === 'ar' ? 'ar-SA' : 'en-US', { dateStyle: 'medium', timeStyle: 'short' });
  }
}
