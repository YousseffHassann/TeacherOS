/** Where a live lesson's video travels: the teacher's own YouTube stream, or the protected provider. */
export type LiveProvider = 'YouTube' | 'Cloudflare';
export type LiveSessionStatus = 'Live' | 'Ended';
/** What became of an ended session's recording. */
export type LiveRecordingStatus = 'Pending' | 'Saved' | 'Unavailable';

export interface LiveSession {
  id: string;
  lessonId: string;
  provider: LiveProvider;
  status: LiveSessionStatus;
  startedAtUtc: string;
  endedAtUtc: string | null;
  /** Null while the session is live. */
  recordingStatus: LiveRecordingStatus | null;
  /** Staff only: students watching right now while live; everyone who joined once ended. */
  viewerCount?: number | null;
  /** Staff only, once ended: how many stayed long enough to be marked present. */
  attendedCount?: number | null;
  /** Staff only, protected sessions while live: the provider is receiving the broadcast. */
  onAir?: boolean | null;
}

/** Which ways of going live the center has. A YouTube link always works. */
export interface LiveOptions {
  protectedAvailable: boolean;
}

/** What the host types into their streaming software for a protected broadcast. */
export interface LiveIngest {
  serverUrl: string;
  streamKey: string;
}

/** YouTube: `url` is the stream's watch link. Protected: a signed HLS manifest URL to renew before it expires. */
export interface LivePlayback {
  provider: LiveProvider;
  url: string;
  expiresInSeconds: number;
}

export interface LiveHeartbeat {
  status: LiveSessionStatus;
  watchedSeconds: number;
}

/** A broadcast the signed-in student can join right now. */
export interface LiveNow {
  sessionId: string;
  lessonId: string;
  lessonTitle: string;
  courseTitle: string;
  startedAtUtc: string;
}
