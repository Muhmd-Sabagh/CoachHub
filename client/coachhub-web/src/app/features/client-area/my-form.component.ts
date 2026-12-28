import { Component, HostListener, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslatePipe } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { fileTooLarge, uploadLimits } from '../../shared/utilities/file-size';
import { isoDate } from '../nutrition-tracking/nutrition-tracking.service';
import { FormQuestion, MyFormsService, PublishedForm, UploadedMedia, hasAnswer } from './my-forms.service';

/** Fill in one form, signed in (D5). One question per row, large controls for phones. */
@Component({
  selector: 'app-my-form',
  standalone: true,
  imports: [FormsModule, RouterLink, TranslatePipe],
  template: `
    <a class="link-button" routerLink="/app/forms">{{ 'form.allForms' | translate }}</a>
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
    @if (done()) {
      <section class="card workbench" role="status"><h1>{{ 'form.thanks' | translate }}</h1><p>{{ 'form.thanksText' | translate }}</p>
        <a class="button button-primary" routerLink="/app">{{ 'form.backHome' | translate }}</a></section>
    } @else if (form(); as f) {
      <section class="dashboard-hero"><div><p class="eyebrow">{{ 'form.answered' | translate: { percent: progress() } }}</p><h1 translate="no"><bdi>{{ f.name }}</bdi></h1></div></section>
      <form class="question-list" (ngSubmit)="submit()">
        @for (question of ordered(); track question.id) {
          <fieldset class="card workbench" [id]="'question-' + question.id" [class.invalid]="!!answerErrors()[question.id] || (touched.has(question.id) && invalid(question))">
            <legend><strong translate="no"><bdi>{{ question.text }}</bdi></strong>@if (question.isRequired) { <span [attr.aria-label]="'form.required' | translate"> *</span> }</legend>
            @switch (question.questionType) {
              @case ('ShortText') { <input [name]="question.id" [attr.aria-label]="question.text" [attr.aria-required]="question.isRequired" [(ngModel)]="answers[question.id]" maxlength="1000" (blur)="touch(question.id)" /> }
              @case ('LongText') { <textarea [name]="question.id" [attr.aria-label]="question.text" [attr.aria-required]="question.isRequired" rows="4" [(ngModel)]="answers[question.id]" maxlength="10000" (blur)="touch(question.id)"></textarea> }
              @case ('Number') { <input type="number" inputmode="decimal" [name]="question.id" [attr.aria-label]="question.text" [attr.aria-required]="question.isRequired" [(ngModel)]="answers[question.id]" (blur)="touch(question.id)" /> }
              @case ('Date') { <input type="date" [name]="question.id" [attr.aria-label]="question.text" [attr.aria-required]="question.isRequired" [(ngModel)]="answers[question.id]" (blur)="touch(question.id)" /> }
              @case ('Boolean') {
                <div class="choice-row">
                  <label><input type="radio" [name]="question.id" [value]="true" [(ngModel)]="answers[question.id]" (change)="touch(question.id)" /> {{ 'form.yes' | translate }}</label>
                  <label><input type="radio" [name]="question.id" [value]="false" [(ngModel)]="answers[question.id]" (change)="touch(question.id)" /> {{ 'form.no' | translate }}</label>
                </div>
              }
              @case ('SingleChoice') {
                <div class="choice-list">@for (option of question.options; track option.id) {
                  <label><input type="radio" [name]="question.id" [value]="option.value" [(ngModel)]="answers[question.id]" (change)="touch(question.id)" /> <span translate="no">{{ option.label }}</span></label>
                }</div>
              }
              @case ('MultipleChoice') {
                <div class="choice-list">@for (option of question.options; track option.id) {
                  <label><input type="checkbox" [checked]="isChosen(question.id, option.value)" (change)="toggle(question.id, option.value, $any($event.target).checked)" /> <span translate="no">{{ option.label }}</span></label>
                }</div>
              }
              @case ('MediaUpload') {
                <label class="button button-secondary">{{ (media()[question.id] ? 'form.replaceFile' : 'form.addFile') | translate }}
                  <input type="file" accept="image/*,application/pdf" hidden (change)="upload(question, $event)" /></label>
                @if (uploading()[question.id]) { <small class="muted">{{ 'form.uploading' | translate }}</small> }
                @if (media()[question.id]; as m) { <small class="muted" translate="no">{{ m.originalFileName }}</small> }
                @if (uploadErrors()[question.id]; as message) { <small class="form-error" role="alert">{{ message }}</small> }
              }
            }
            @if (touched.has(question.id) && invalid(question)) { <small class="form-error">{{ 'form.answerRequired' | translate }}</small> }
            @if (answerErrors()[question.id]; as message) { <small class="form-error" role="alert">{{ message }}</small> }
          </fieldset>
        }
        <button class="button button-primary button-block" type="submit" [disabled]="saving()">{{ (saving() ? 'form.sending' : 'form.send') | translate }}</button>
      </form>
    } @else if (!error()) { <p class="table-message">{{ 'common.loading' | translate }}</p> }
  `,
  styles: [`.question-list { display: grid; gap: 12px; }
    fieldset { border: 1px solid var(--gray-200); margin: 0; }
    fieldset.invalid { border-color: var(--error); }
    legend { padding: 0 4px; }
    small.form-error { display: block; margin-top: 8px; }
    .choice-list, .choice-row { display: grid; gap: 8px; }
    .choice-row { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .choice-list label, .choice-row label { display: flex; align-items: center; gap: 8px; min-height: 44px; }`],
})
export class MyFormComponent implements OnInit {
  readonly form = signal<PublishedForm | null>(null);
  answers: Record<string, unknown> = {};
  readonly media = signal<Record<string, UploadedMedia>>({});
  readonly uploading = signal<Record<string, boolean>>({});
  /** Why a question's file wasn't uploaded, shown at that question: the top of a long form is off the screen. */
  readonly uploadErrors = signal<Record<string, string>>({});
  /** Why the server refused an answer, shown at that question. */
  readonly answerErrors = signal<Record<string, string>>({});
  touched = new Set<string>();
  readonly saving = signal(false);
  readonly done = signal(false);
  readonly error = signal('');

  constructor(private readonly api: MyFormsService, private readonly route: ActivatedRoute, private readonly i18n: I18nService) {}

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id') ?? '';
    this.api.get(id).subscribe({ next: form => (this.form.set(form)), error: e => (this.error.set(apiErrorMessage(e))) });
  }

  /** Asks before answers that were not sent are lost: leaving the page, or closing the tab. */
  canLeave(): boolean { return !this.unsent() || confirm(this.i18n.translate('form.confirmLeave')); }
  @HostListener('window:beforeunload', ['$event'])
  warnBeforeClosing(event: BeforeUnloadEvent): void { if (this.unsent()) event.preventDefault(); }
  private unsent(): boolean {
    return !this.done() && !!this.form()?.questions.some(q => hasAnswer(q, this.answers[q.id], this.media()[q.id]?.id));
  }

  /** Questions in section order, then question order. */
  ordered(): FormQuestion[] {
    const form = this.form();
    if (!form) return [];
    const sectionOrder = new Map(form.sections.map(section => [section.id, section.order]));
    return [...form.questions].sort((a, b) =>
      (sectionOrder.get(a.sectionId ?? '') ?? -1) - (sectionOrder.get(b.sectionId ?? '') ?? -1) || a.order - b.order);
  }

  touch(id: string): void { this.touched.add(id); }
  isChosen(id: string, value: string): boolean { return Array.isArray(this.answers[id]) && (this.answers[id] as string[]).includes(value); }
  toggle(id: string, value: string, chosen: boolean): void {
    const current = Array.isArray(this.answers[id]) ? (this.answers[id] as string[]) : [];
    this.answers[id] = chosen ? [...new Set([...current, value])] : current.filter(item => item !== value);
    this.touch(id);
  }
  invalid(question: FormQuestion): boolean {
    return question.isRequired && !hasAnswer(question, this.answers[question.id], this.media()[question.id]?.id);
  }
  progress(): number {
    const form = this.form();
    if (!form?.questions.length) return 0;
    const answered = form.questions.filter(q => hasAnswer(q, this.answers[q.id], this.media()[q.id]?.id)).length;
    return Math.round((answered / form.questions.length) * 100);
  }

  upload(question: FormQuestion, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const tooLarge = fileTooLarge(file, uploadLimits.image, this.i18n);
    this.uploadErrors.update(x => ({ ...x, [question.id]: tooLarge ?? '' }));
    if (tooLarge) return;
    this.touch(question.id);
    this.uploading.update(x => ({ ...x, [question.id]: true }));
    this.api.upload(file).pipe(finalize(() => this.uploading.update(x => ({ ...x, [question.id]: false })))).subscribe({
      next: media => this.media.update(x => ({ ...x, [question.id]: media })),
      error: e => this.uploadErrors.update(x => ({ ...x, [question.id]: apiErrorMessage(e) })),
    });
  }

  submit(): void {
    const form = this.form();
    if (!form) return;
    form.questions.forEach(question => this.touch(question.id));
    this.answerErrors.set({});
    const firstInvalid = this.ordered().find(question => this.invalid(question));
    if (firstInvalid) {
      this.scrollTo(firstInvalid);
      return;
    }
    const answers = form.questions
      .filter(question => hasAnswer(question, this.answers[question.id], this.media()[question.id]?.id))
      .map(question => ({
        questionId: question.id,
        value: question.questionType === 'MediaUpload' ? null : this.answers[question.id],
        mediaId: this.media()[question.id]?.id ?? null,
      }));
    this.saving.set(true); this.error.set('');
    this.api.submit(form.definitionId, answers, isoDate(new Date())).pipe(finalize(() => (this.saving.set(false)))).subscribe({
      next: () => { this.done.set(true); window.scrollTo({ top: 0 }); },
      error: e => this.refused(e),
    });
  }

  /** The API names the question whose answer it refuses; anything else is shown at the top. */
  private refused(error: unknown): void {
    const errors = error instanceof HttpErrorResponse ? (error.error as { errors?: Record<string, string[]> } | null)?.errors ?? {} : {};
    const refused = this.ordered().filter(question => errors[question.id]?.length);
    if (!refused.length) {
      this.error.set(apiErrorMessage(error));
      window.scrollTo({ top: 0 });
      return;
    }
    this.answerErrors.set(Object.fromEntries(refused.map(question => [question.id, errors[question.id][0]])));
    this.scrollTo(refused[0]);
  }
  private scrollTo(question: FormQuestion): void {
    document.getElementById(`question-${question.id}`)?.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }
}
