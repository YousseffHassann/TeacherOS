import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';

export type ForecastConfidence = 'Low' | 'Medium' | 'High';
export type ForecastOutlook = 'AtRisk' | 'Borderline' | 'OnTrack';

export interface ForecastReviewTopic {
  topicId: string;
  topicName: string;
  score: number;
  /** Exam points the student is expected to lose on this topic. */
  pointsAtStake: number;
}

export interface StudentExamForecast {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  predictedPercent: number | null;
  /** Share (0–1) of the exam's points the prediction is based on. */
  coverage: number;
  confidence: ForecastConfidence;
  outlook: ForecastOutlook | null;
  review: ForecastReviewTopic[];
  unpractisedTopics: string[];
  /** First graded attempt, for exams already taken. */
  actualPercent: number | null;
}

export interface ForecastAccuracy {
  studentCount: number;
  meanAbsoluteError: number;
  withinTenShare: number;
}

export interface ExamForecast {
  examId: string;
  examTitle: string;
  passPercent: number;
  maxScore: number;
  taggedShare: number;
  classAverage: number | null;
  onTrackCount: number;
  borderlineCount: number;
  atRiskCount: number;
  unknownCount: number;
  accuracy: ForecastAccuracy | null;
  students: StudentExamForecast[];
}

export interface MyExamForecast {
  examId: string;
  examTitle: string;
  courseTitle: string;
  availableFromUtc: string | null;
  passPercent: number;
  predictedPercent: number;
  outlook: ForecastOutlook;
  confidence: ForecastConfidence;
  review: ForecastReviewTopic[];
}

@Injectable({ providedIn: 'root' })
export class ForecastApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/exams`;

  exam(examId: string): Observable<ExamForecast> {
    return this.http.get<ExamForecast>(`${this.base}/${examId}/forecast`);
  }

  /** Student: forecasts for the exams still ahead. */
  mine(): Observable<MyExamForecast[]> {
    return this.http.get<MyExamForecast[]>(`${this.base}/my-forecasts`);
  }
}
