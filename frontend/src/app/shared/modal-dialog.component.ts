import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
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
      <div class="modal-backdrop" (click)="onBackdropClick()">
        <div
          #dialogCard
          class="modal-card"
          role="dialog"
          aria-modal="true"
          [attr.aria-labelledby]="titleId()"
          tabindex="-1"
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
      width: min(500px, 100%);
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
export class ModalDialogComponent {
  readonly open = input<boolean>(false);
  readonly title = input.required<string>();
  readonly titleId = input<string>('modal-title');
  readonly busy = input<boolean>(false);
  readonly closeRequested = output<void>();

  private readonly dialogCard = viewChild<ElementRef<HTMLDivElement>>('dialogCard');
  private previouslyFocused: HTMLElement | null = null;

  constructor() {
    effect(() => {
      if (this.open()) {
        this.previouslyFocused =
          typeof document !== 'undefined' && document.activeElement instanceof HTMLElement
            ? document.activeElement
            : null;
        queueMicrotask(() => {
          const card = this.dialogCard()?.nativeElement;
          const focusable = card?.querySelector<HTMLElement>(
            'input:not([disabled]), textarea:not([disabled]), select:not([disabled]), button:not([disabled])'
          );
          (focusable ?? card)?.focus();
        });
      } else if (this.previouslyFocused) {
        this.previouslyFocused.focus();
        this.previouslyFocused = null;
      }
    });
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.open()) {
      this.requestClose();
    }
  }

  onBackdropClick(): void {
    this.requestClose();
  }

  requestClose(): void {
    if (!this.busy()) {
      this.closeRequested.emit();
    }
  }
}
