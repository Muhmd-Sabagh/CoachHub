import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { AssessmentReviewStore } from './assessments.service';
import { AssessmentsComponent } from './assessments.component';

describe('AssessmentsComponent', () => {
  it('starts every new form empty', () => {
    TestBed.configureTestingModule({
      declarations: [AssessmentsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), AssessmentReviewStore],
    }).overrideComponent(AssessmentsComponent, { set: { template: '' } });
    const component = TestBed.createComponent(AssessmentsComponent).componentInstance;
    component.startForm();
    component.newForm().name = 'Weekly';
    component.newForm().formType = 'CheckIn';
    component.startForm();
    expect(component.newForm()).toEqual({ name: '', formType: 'InitialAssessment' });
  });
});
