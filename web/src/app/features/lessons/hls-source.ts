export interface HlsAttachOptions {
  /** A broadcast in progress: stay close to its live edge. */
  live?: boolean;
  /** Start (or resume) on-demand playback at this second. */
  startAt?: number;
  /** The stream could not be loaded or has stopped for good — e.g. a broadcast that has not begun. */
  onFatal?: () => void;
}

/**
 * Points a <video> at an HLS manifest and returns a function that detaches it again.
 * hls.js feeds the element wherever the browser can take it (loaded on demand, so only a page
 * that actually plays a stream pays for the library); iPhone Safari, which cannot, plays HLS
 * by itself.
 */
export async function attachHls(
  video: HTMLVideoElement,
  url: string,
  options: HlsAttachOptions = {},
): Promise<() => void> {
  const { default: Hls } = await import('hls.js');

  if (Hls.isSupported()) {
    const hls = new Hls({
      ...(options.live ? { liveSyncDurationCount: 3 } : {}),
      ...(options.startAt ? { startPosition: options.startAt } : {}),
    });
    hls.on(Hls.Events.ERROR, (_event, data) => {
      if (!data.fatal) return;
      // A decoder hiccup is recoverable in place; anything else means the source is gone.
      if (data.type === Hls.ErrorTypes.MEDIA_ERROR) hls.recoverMediaError();
      else options.onFatal?.();
    });
    hls.loadSource(url);
    hls.attachMedia(video);
    return () => hls.destroy();
  }

  if (video.canPlayType('application/vnd.apple.mpegurl')) {
    const onError = () => options.onFatal?.();
    const onMetadata = () => {
      if (options.startAt) video.currentTime = options.startAt;
    };
    video.addEventListener('error', onError);
    video.addEventListener('loadedmetadata', onMetadata, { once: true });
    video.src = url;
    return () => {
      video.removeEventListener('error', onError);
      video.removeEventListener('loadedmetadata', onMetadata);
      video.removeAttribute('src');
      video.load();
    };
  }

  options.onFatal?.();
  return () => {};
}
