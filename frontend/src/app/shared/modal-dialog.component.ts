import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  OnDestroy,
  effect,
  input,
  output,
  viewChild
} from '@angular/core';

@Component({
  selector: 'app-modal-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (open()) {
      <div
        class="modal-backdrop"
        (mousedown)="onBackdropMouseDown($event)"
        (click)="onBackdropClick($event)"
      >
        <div
          #dialogCard
          class="modal-card"
          role="dialog"
          aria-modal="true"
          [attr.aria-labelledby]="titleId()"
          tabindex="-1"
          (keydown)="onDialogKeyDown($event)"
          (click)="$event.stopPropagation()"
        >
          <div class="modal-header">
            <h2 [id]="titleId()">{{ title() }}</h2>
            <button
              type="button"
              class="icon-close"
              aria-label="Fechar modal"
              [disabled]="busy()"
              (click)="requestClose()"
            >
              ×
            </button>
          </div>
          <div class="modal-body">
            <ng-content />
          </div>
        </div>
      </div>
    }
  `,
  styles: [`
    .modal-backdrop {
      position: fixed;
      inset: 0;
      background: rgba(15, 23, 42, 0.42);
      backdrop-filter: blur(2px);
      display: flex;
      align-items: center;
      justify-content: center;
      z-index: 60;
      padding: 16px;
    }

    .modal-card {
      width: min(520px, 100%);
      max-height: 90vh;
      overflow-y: auto;
      background: #fff;
      border-radius: 14px;
      border: 1px solid #e2e8f0;
      box-shadow: 0 20px 48px rgba(15, 23, 42, 0.22);
    }

    .modal-header {
      padding: 16px 20px;
      border-bottom: 1px solid #e2e8f0;
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
    }

    .modal-header h2 {
      margin: 0;
      font-size: 15.5px;
      font-weight: 700;
      color: #0f172a;
    }

    .icon-close {
      width: 30px;
      height: 30px;
      border-radius: 8px;
      border: 1px solid #e2e8f0;
      background: #f8fafc;
      color: #334155;
      font-size: 18px;
      line-height: 1;
      cursor: pointer;
    }

    .icon-close:hover:not(:disabled) { background: #e2e8f0; color: #0f172a; }
    .icon-close:disabled { opacity: 0.45; cursor: not-allowed; }
  `]
})
export class ModalDialogComponent implements OnDestroy {
  readonly open = input<boolean>(false);
  readonly title = input.required<string>();
  readonly titleId = input<string>('modal-title');
  readonly busy = input<boolean>(false);
  readonly closeRequested = output<void>();

  private readonly dialogCard = viewChild<ElementRef<HTMLDivElement>>('dialogCard');
  private previouslyFocused: HTMLElement | null = null;
  private mouseDownOnBackdrop = false;

  constructor() {
    effect(() => {
      if (this.open()) {
        this.previouslyFocused =
          typeof document !== 'undefined' && document.activeElement instanceof HTMLElement
            ? document.activeElement
            : null;
        if (typeof document !== 'undefined') {
          document.body.style.overflow = 'hidden';
        }
        queueMicrotask(() => {
          const card = this.dialogCard()?.nativeElement;
          const focusable = this.getFocusableElements(card);
          (focusable[0] ?? card)?.focus();
        });
      } else {
        this.restoreEnvironment();
      }
    });
  }

  ngOnDestroy(): void {
    this.restoreEnvironment();
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.open()) {
      this.requestClose();
    }
  }

  onDialogKeyDown(event: KeyboardEvent): void {
    if (event.key !== 'Tab') return;
    const card = this.dialogCard()?.nativeElement;
    const focusable = this.getFocusableElements(card);
    if (focusable.length === 0) {
      event.preventDefault();
      return;
    }

    const first = focusable[0];
    const last = focusable[focusable.length - 1];
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  }

  onBackdropMouseDown(event: MouseEvent): void {
    this.mouseDownOnBackdrop = event.target === event.currentTarget;
  }

  onBackdropClick(event: MouseEvent): void {
    if (this.mouseDownOnBackdrop && event.target === event.currentTarget) {
      this.requestClose();
    }
    this.mouseDownOnBackdrop = false;
  }

  requestClose(): void {
    if (!this.busy()) {
      this.closeRequested.emit();
    }
  }

  private getFocusableElements(container?: HTMLElement): HTMLElement[] {
    if (!container) return [];
    return Array.from(
      container.querySelectorAll<HTMLElement>(
        'a[href], button:not([disabled]), input:not([disabled]), textarea:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])'
      )
    );
  }

  private restoreEnvironment(): void {
    if (typeof document !== 'undefined') {
      document.body.style.overflow = '';
    }
    if (this.previouslyFocused?.isConnected) {
      this.previouslyFocused.focus();
    }
    this.previouslyFocused = null;
  }
}
