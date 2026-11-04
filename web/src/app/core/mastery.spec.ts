import { topicRef } from './mastery';

describe('topicRef', () => {
  const loaded = { id: 't-1', name: 'Ratios' };

  it('sends nothing for a blank topic', () => {
    expect(topicRef('   ', loaded)).toEqual({ topicId: null, topicName: null });
    expect(topicRef(null)).toEqual({ topicId: null, topicName: null });
  });

  it('keeps the loaded topic by id while its name is unchanged', () => {
    expect(topicRef(' Ratios ', loaded)).toEqual({ topicId: 't-1', topicName: null });
  });

  it('sends a changed or new name for the server to find or create', () => {
    expect(topicRef('Fractions', loaded)).toEqual({ topicId: null, topicName: 'Fractions' });
    expect(topicRef('ratios', loaded)).toEqual({ topicId: null, topicName: 'ratios' });
    expect(topicRef(' Percentages ')).toEqual({ topicId: null, topicName: 'Percentages' });
  });
});
