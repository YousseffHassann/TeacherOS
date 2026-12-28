import { HttpErrorResponse } from '@angular/common/http';
import { ApiProblem } from './models';

/** Reads the most useful message out of an API error. */
export function problemText(response: HttpErrorResponse, fallback: string): string {
  const problem = response.error as ApiProblem | null;
  const field = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
  return field ?? problem?.detail ?? fallback;
}
