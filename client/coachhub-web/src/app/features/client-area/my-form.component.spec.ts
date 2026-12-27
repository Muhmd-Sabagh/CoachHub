import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MyFormComponent } from './my-form.component';
import { FormQuestion, MyFormsService } from './my-forms.service';

describe('MyFormComponent', () => {
  const question = { id: 'q-1', text: 'Front photo', questionType: 'MediaUpload', isRequired: false, options: [], order: 0 } as unknown as FormQuestion;
  const api = { get: vi.fn(() => of({ name: 'Weekly', sections: [], questions: [question] })), upload: vi.fn(() => of({ id: 'm', originalFileName: 'front.jpg' })) };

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
});
