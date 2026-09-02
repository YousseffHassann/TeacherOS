import { toEmbedTarget } from './link-embed';

describe('toEmbedTarget', () => {
  it('rewrites the common YouTube URL shapes to the nocookie embed player', () => {
    const shapes = [
      'https://www.youtube.com/watch?v=dQw4w9WgXcQ',
      'https://youtube.com/watch?v=dQw4w9WgXcQ&ab_channel=Foo',
      'https://m.youtube.com/watch?v=dQw4w9WgXcQ',
      'https://youtu.be/dQw4w9WgXcQ',
      'https://www.youtube.com/shorts/dQw4w9WgXcQ',
      'https://www.youtube.com/live/dQw4w9WgXcQ',
      'https://www.youtube.com/embed/dQw4w9WgXcQ',
    ];
    for (const raw of shapes) {
      const target = toEmbedTarget(raw)!;
      expect(target.video, raw).toBe(true);
      expect(target.url, raw).toContain('youtube-nocookie.com/embed/dQw4w9WgXcQ');
    }
  });

  it('carries the start time over, including h/m/s forms', () => {
    expect(toEmbedTarget('https://youtu.be/dQw4w9WgXcQ?t=90')!.url).toContain('start=90');
    expect(toEmbedTarget('https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=1m30s')!.url).toContain('start=90');
    expect(toEmbedTarget('https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=1h2m3s')!.url).toContain('start=3723');
  });

  it('embeds playlists as a videoseries player', () => {
    const target = toEmbedTarget('https://www.youtube.com/playlist?list=PL123456789A')!;
    expect(target.video).toBe(true);
    expect(target.url).toContain('embed/videoseries');
    expect(target.url).toContain('list=PL123456789A');
  });

  it('rewrites Vimeo and Google Drive links to their embed endpoints', () => {
    expect(toEmbedTarget('https://vimeo.com/123456')!.url).toBe('https://player.vimeo.com/video/123456');
    expect(toEmbedTarget('https://drive.google.com/file/d/abc_123/view?usp=sharing')!.url).toBe(
      'https://drive.google.com/file/d/abc_123/preview',
    );
  });

  it('passes other http(s) pages through unchanged, as non-video', () => {
    const target = toEmbedTarget('https://example.com/article')!;
    expect(target).toEqual({ url: 'https://example.com/article', video: false });
  });

  it('rejects what a frame must never load', () => {
    expect(toEmbedTarget('javascript:alert(1)')).toBeNull();
    expect(toEmbedTarget('not a url')).toBeNull();
    // A malformed YouTube link degrades to a plain page frame rather than a broken player.
    expect(toEmbedTarget('https://www.youtube.com/watch?v=short')!.video).toBe(false);
  });
});
