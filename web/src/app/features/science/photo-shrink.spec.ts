import { MAX_PHOTO_SIDE, fitWithin, preparePhoto } from './photo-shrink';

describe('fitWithin', () => {
  it('scales a phone photo down by its longer side, keeping the proportions', () => {
    expect(fitWithin(4000, 3000, MAX_PHOTO_SIDE)).toEqual({ width: 2000, height: 1500 });
    expect(fitWithin(3000, 4000, MAX_PHOTO_SIDE)).toEqual({ width: 1500, height: 2000 });
  });

  it('never enlarges a small picture', () => {
    expect(fitWithin(800, 600, MAX_PHOTO_SIDE)).toEqual({ width: 800, height: 600 });
  });

  it('keeps a very thin picture at least one pixel wide', () => {
    expect(fitWithin(10, 40000, MAX_PHOTO_SIDE)).toEqual({ width: 1, height: 2000 });
  });
});

describe('preparePhoto', () => {
  it('passes a small photo through untouched, named by what it really is', async () => {
    const picked = new File([new Uint8Array(2048)], 'IMG_0042.JPEG', { type: 'image/jpeg' });

    const ready = await preparePhoto(picked);

    expect(ready.name).toBe('IMG_0042.jpg');
    expect(ready.type).toBe('image/jpeg');
    expect(ready.size).toBe(picked.size);
  });

  it('gives a nameless camera capture a name the server accepts', async () => {
    const ready = await preparePhoto(new File([new Uint8Array(16)], '', { type: 'image/png' }));
    expect(ready.name).toBe('photo.png');
  });
});
