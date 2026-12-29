import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MyFormComponent } from './my-form.component';
import { FormQuestion, MyFormsService } from './my-forms.service';

describe('MyFormComponent', () => {
  const question = { id: 'q-1', text: 'Front photo', questionType: 'MediaUpload', isRequired: false, options: [], order: 0 } as unknown as FormQuestion;
  const api = { submit: vi.fn(), get: vi.fn(() => of({ name: 'Weekly', sections: [], questions: [question] })), upload: vi.fn(() => of({ id: 'm', originalFileName: 'front.jpg' })) };

  const choose = (size: number): Event => {
    const file = new File([''], 'front.jpg');
    Object.defineProperty(file, 'size', { value: size });
    return { target: { files: [file], value: 'front.jpg' } } as unknown as Event;
  };

  beforeEach(() => {
    vi.clearAllMocks();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: MyFormsService, useValue: api },
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: new Map([['id', 'f-1']]) } } },
      ],
    });
  });

  it('refuses a photo over 20 MB at its question, without sending it', async () => {
    const fixture = TestBed.createComponent(MyFormComponent);
    await fixture.whenStable();

    fixture.componentInstance.upload(question, choose(20 * 1024 * 1024 + 1));
    await fixture.whenStable();
    expect(api.upload).not.toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('fieldset [role="alert"]').textContent).toContain('larger than 20 MB');

    fixture.componentInstance.upload(question, choose(1024));
    await fixture.whenStable();
    expect(api.upload).toHaveBeenCalledOnce();
    expect(fixture.nativeElement.querySelector('fieldset [role="alert"]')).toBeNull();
  });

  const weight = { id: 'q-2', text: 'Weight', questionType: 'Number', isRequired: true, options: [], order: 0 } as unknown as FormQuestion;

  it('shows a refused answer at its question', async () => {
    api.get.mockReturnValueOnce(of({ name: 'Weekly', sections: [], questions: [weight] }));
    api.submit.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 400, error: { errors: { 'q-2': ['Weight is too high.'] } } })));
    Element.prototype.scrollIntoView = vi.fn();
    const fixture = TestBed.createComponent(MyFormComponent);
    await fixture.whenStable();

    fixture.componentInstance.answers['q-2'] = 900;
    fixture.componentInstance.submit();
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('#question-q-2 [role="alert"]').textContent).toContain('Weight is too high.');
    expect(fixture.componentInstance.error()).toBe('');
  });

  it('asks before leaving with unsent answers only', async () => {
    api.get.mockReturnValueOnce(of({ name: 'Weekly', sections: [], questions: [weight] }));
    const ask = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const fixture = TestBed.createComponent(MyFormComponent);
    await fixture.whenStable();

    expect(fixture.componentInstance.canLeave()).toBe(true);
    fixture.componentInstance.answers['q-2'] = 80;
    expect(fixture.componentInstance.canLeave()).toBe(false);
    fixture.componentInstance.done.set(true);
    expect(fixture.componentInstance.canLeave()).toBe(true);
    expect(ask).toHaveBeenCalledOnce();
  });
});
