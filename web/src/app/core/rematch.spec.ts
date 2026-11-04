import { RematchQuestion, RematchSet, nextQuestion } from './rematch';

const q = (id: string, sortOrder: number, answered: boolean): RematchQuestion => ({
  id, sortOrder, answered, questionType: 'Mcq', questionText: id, topicName: 'Ratios', options: [],
  isCorrect: answered ? true : null, selectedOptionId: null, answerText: null,
  correctOptionId: null, correctAnswer: null, explanation: null,
});

const set = (questions: RematchQuestion[]): RematchSet => ({
  id: 's', courseId: 'c', courseTitle: 'Math', status: 'Open', questionCount: questions.length,
  answeredCount: questions.filter((x) => x.answered).length, correctCount: 0, xpAwarded: 0,
  createdAtUtc: '', completedAtUtc: null, questions,
});

describe('nextQuestion', () => {
  it('is the first unanswered question in round order', () => {
    expect(nextQuestion(set([q('c', 2, false), q('a', 0, true), q('b', 1, false)]))?.id).toBe('b');
  });

  it('is null once every question is answered', () => {
    expect(nextQuestion(set([q('a', 0, true), q('b', 1, true)]))).toBeNull();
  });
});
