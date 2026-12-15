import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { forkJoin } from 'rxjs';
import { AdminApiService } from '../../core/services/admin-api.service';
import { AdminAuthService } from '../../core/services/admin-auth.service';
import { AdminLanguageService } from '../../core/services/admin-language.service';
import { Dispute, DisputeAttachment } from '../../core/models/admin.models';

@Component({
  selector: 'app-dispute-detail',
  imports: [FormsModule],
  templateUrl: './dispute-detail.component.html',
  styleUrl: './dispute-detail.component.scss',
})
export class DisputeDetailComponent implements OnInit {
  protected readonly api  = inject(AdminApiService);
  protected readonly auth = inject(AdminAuthService);
  protected readonly lang = inject(AdminLanguageService);
  private readonly route  = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected dispute      = signal<Dispute | null>(null);
  protected loading      = signal(true);
  protected error        = signal('');

  protected showReqInfo  = signal(false);
  protected reqNote      = signal('');
  protected reqDeadline  = signal(7);
  protected reqLoading   = signal(false);
  protected reqError     = signal('');

  // Send the dispute documents to the buyer for court.
  protected showSendDocs    = signal(false);
  protected sendDocsFiles   = signal<File[]>([]);
  protected sendDocsLoading = signal(false);
  protected sendDocsError   = signal('');


  // Admin decision (13 Dec 2026): refunded / back to inspection, confirmed
  // in a modal before anything is sent.
  protected decideChoice  = signal<'refunded' | 'inspection' | null>(null);
  protected decideNote    = signal('');
  protected decideLoading = signal(false);
  protected decideError   = signal('');

  // Same permission code as before (admin.disputes.decide): it gates the
  // operator actions above and the decision. The code itself is seeded
  // in the database, so it is kept unchanged.
  protected readonly canOperate = this.auth.hasPermission('admin.disputes.decide');

  ngOnInit(): void {
    const id = Number(this.route.snapshot.paramMap.get('id'));
    if (!id) { this.router.navigate(['/disputes']); return; }
    this.load(id);
  }

  protected load(id?: number): void {
    const targetId = id ?? (this.dispute()?.id ?? 0);
    this.loading.set(true);
    this.api.getDispute(targetId).subscribe({
      next: (res) => {
        this.loading.set(false);
        if (res.success) {
          if (res.data) this.dispute.set(res.data);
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

  protected openReqInfo(): void { this.showReqInfo.set(true); this.reqNote.set(''); this.reqDeadline.set(7); this.reqError.set(''); }
  protected closeReqInfo(): void { this.showReqInfo.set(false); this.reqLoading.set(false); }

  protected submitReqInfo(): void {
    if (this.reqLoading() || !this.reqDeadline() || this.adminReply()) return;
    this.reqLoading.set(true); this.reqError.set('');
    this.api.requestDisputeInfo(this.dispute()!.id, { note: this.reqNote().trim() || undefined, deadlineDays: this.reqDeadline() }).subscribe({
      next: (res) => {
        this.reqLoading.set(false);
        if (res.success) { this.dispute.set(res.data as Dispute); this.closeReqInfo(); }
        else this.reqError.set(res.message ?? this.lang.t('error_generic'));
      },
      error: (err: HttpErrorResponse) => { this.reqLoading.set(false); this.reqError.set(err.error?.message ?? this.lang.t('error_generic')); },
    });
  }

  protected openSendDocs(): void { this.showSendDocs.set(true); this.sendDocsFiles.set([]); this.sendDocsError.set(''); }
  protected closeSendDocs(): void { this.showSendDocs.set(false); this.sendDocsLoading.set(false); }

  protected onSendDocsFiles(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.sendDocsFiles.set(Array.from(target.files ?? []).slice(0, 5));
  }

  protected submitSendDocs(): void {
    if (this.sendDocsLoading() || !this.sendDocsFiles().length) return;
    this.sendDocsLoading.set(true); this.sendDocsError.set('');
    const files = this.sendDocsFiles();
    forkJoin(files.map((file) => this.api.uploadDisputeFile(file))).subscribe({
      next: (uploads) => {
        const fileIds = uploads.map((res) => res.data?.fileId).filter((id): id is string => !!id);
        if (fileIds.length !== files.length) {
          this.sendDocsLoading.set(false);
          this.sendDocsError.set(this.lang.t('error_generic'));
          return;
        }
        this.api.sendDisputeDocuments(this.dispute()!.id, { filePublicIds: fileIds }).subscribe({
          next: (res) => {
            this.sendDocsLoading.set(false);
            if (res.success) { if (res.data) this.dispute.set(res.data as Dispute); this.closeSendDocs(); }
            else this.sendDocsError.set(res.message ?? this.lang.t('error_generic'));
          },
          error: (err: HttpErrorResponse) => { this.sendDocsLoading.set(false); this.sendDocsError.set(err.error?.message ?? this.lang.t('error_generic')); },
        });
      },
      error: (err: HttpErrorResponse) => { this.sendDocsLoading.set(false); this.sendDocsError.set(err.error?.message ?? this.lang.t('error_generic')); },
    });
  }

  protected openDecide(choice: 'refunded' | 'inspection'): void {
    this.decideChoice.set(choice); this.decideNote.set(''); this.decideError.set('');
  }
  protected closeDecide(): void { this.decideChoice.set(null); this.decideLoading.set(false); }

  protected submitDecide(): void {
    const choice = this.decideChoice();
    if (this.decideLoading() || !choice) return;
    this.decideLoading.set(true); this.decideError.set('');
    this.api.decideDispute(this.dispute()!.id, {
      decision: choice,
      note: this.decideNote().trim() || undefined,
    }).subscribe({
      next: (res) => {
        this.decideLoading.set(false);
        if (res.success) { if (res.data) this.dispute.set(res.data as Dispute); this.closeDecide(); }
        else this.decideError.set(res.message ?? this.lang.t('error_generic'));
      },
      error: (err: HttpErrorResponse) => { this.decideLoading.set(false); this.decideError.set(err.error?.message ?? this.lang.t('error_generic')); },
    });
  }


  protected buyerAttachments(): DisputeAttachment[] {
    const dispute = this.dispute();
    if (!dispute) return [];
    const adminAttachmentIds = new Set((dispute.messages ?? [])
      .filter((m) => m.senderType === 'admin' && !m.isInternalNote)
      .flatMap((m) => m.attachments.map((a) => a.id)));
    const all = [...(dispute.attachments ?? []),
      ...(dispute.messages ?? []).filter((m) => m.senderType !== 'admin').flatMap((m) => m.attachments)];
    return [...new Map(all.filter((a) => !adminAttachmentIds.has(a.id)).map((a) => [a.id, a])).values()]
      .sort((a, b) => a.createdAt.localeCompare(b.createdAt) || a.id - b.id);
  }

  protected adminReply(): { adminReply: string; adminName: string | null; fileUrl: string | null; fileName: string | null; createdAt: string } | null {
    const visible = [...(this.dispute()?.messages ?? [])]
      .filter((m) => m.senderType === 'admin' && !m.isInternalNote)
      .sort((a, b) => b.createdAt.localeCompare(a.createdAt) || b.id - a.id);
    if (!visible.length) return null;
    const latest = visible[0];
    const textMessage = visible.find((m) => !!m.message?.trim());
    const fileMessage = visible.find((m) => m.attachments.length > 0);
    const file = fileMessage?.attachments[0] ?? null;
    return {
      adminReply: textMessage?.message ?? '',
      adminName: (textMessage ?? latest).senderName,
      fileUrl: file?.fileUrl ?? null,
      fileName: file?.fileName ?? null,
      createdAt: latest.createdAt,
    };
  }

  protected back(): void { this.router.navigate(['/disputes']); }

  protected statusBadge(status: string): string {
    switch (status) {
      case 'under_review':    return 'badge badge-warning';
      case 'awaiting_info':   return 'badge badge-info';
      case 'resolved_buyer':  return 'badge badge-success';
      case 'resolved_seller': return 'badge badge-purple';
      case 'closed':          return 'badge badge-neutral';
      default: return 'badge badge-neutral';
    }
  }

  protected statusLabel(status: string): string {
    const map: Record<string, string> = {
      under_review:    this.lang.t('dis_status_under_review'),
      awaiting_info:   this.lang.t('dis_status_awaiting_info'),
      resolved_buyer:  this.lang.t('dis_status_resolved_buyer'),
      resolved_seller: this.lang.t('dis_status_resolved_seller'),
      closed:          this.lang.t('dis_status_closed'),
    };
    return map[status] ?? status;
  }

  protected formatDate(dt: string | null | undefined): string {
    if (!dt) return '—';
    return new Date(dt).toLocaleString(this.lang.currentLang() === 'ar' ? 'ar-SA' : 'en-US', { dateStyle: 'medium', timeStyle: 'short' });
  }

  /** Reason in the UI language, falling back to the other language, then '—'. */
  protected reasonLabel(): string {
    const d = this.dispute();
    if (!d) return '—';
    const label = this.lang.currentLang() === 'ar'
      ? (d.reasonNameAr ?? d.reasonNameEn)
      : (d.reasonNameEn ?? d.reasonNameAr);
    return label ?? '—';
  }

  protected isResolved(): boolean {
    const s = this.dispute()?.status ?? '';
    return s === 'resolved_buyer' || s === 'resolved_seller' || s === 'closed';
  }
}
