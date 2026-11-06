/** Muthabr Arena — live quiz games and the XP league they feed. Mirrors Application/Arena DTOs. */

export type ArenaStatus = 'Draft' | 'Lobby' | 'Question' | 'Reveal' | 'Finished';
export type ArenaQuestionType = 'Mcq' | 'TrueFalse';
export type XpSource =
  | 'ArenaPlayed'
  | 'ArenaCorrect'
  | 'ArenaPodium'
  | 'ArenaChampion'
  | 'ArenaPerfect'
  | 'ArenaStreak'
  | 'ArenaFastest'
  | 'RematchCompleted';

// ---- Builder -------------------------------------------------------------

export interface ArenaOptionPayload {
  optionText: string;
  isCorrect: boolean;
}

export interface ArenaQuestionPayload {
  questionType: ArenaQuestionType;
  questionText: string;
  options: ArenaOptionPayload[];
  timeLimitSeconds: number | null;
  points: number;
  explanation: string | null;
  /** The mastery-map topic: a known id, or a name found or created under the course's subject. */
  topicId?: string | null;
  topicName?: string | null;
}

export interface ArenaOption {
  id: string;
  optionText: string;
  isCorrect: boolean;
  sortOrder: number;
}

export interface ArenaQuestion {
  id: string;
  sortOrder: number;
  questionType: ArenaQuestionType;
  questionText: string;
  timeLimitSeconds: number | null;
  points: number;
  explanation: string | null;
  options: ArenaOption[];
  topicId: string | null;
  topicName: string | null;
}

export interface Arena {
  id: string;
  courseId: string;
  courseTitle: string;
  groupId: string | null;
  groupName: string | null;
  title: string;
  joinCode: string;
  status: ArenaStatus;
  defaultTimeLimitSeconds: number;
  currentQuestionIndex: number;
  playerCount: number;
  createdAtUtc: string;
  startedAtUtc: string | null;
  finishedAtUtc: string | null;
  questions: ArenaQuestion[];
}

export interface ArenaListItem {
  id: string;
  title: string;
  courseTitle: string;
  groupName: string | null;
  joinCode: string;
  status: ArenaStatus;
  questionCount: number;
  playerCount: number;
  createdAtUtc: string;
  finishedAtUtc: string | null;
}

// ---- Live ----------------------------------------------------------------

export interface ArenaPlayer {
  id: string;
  studentId: string;
  name: string;
  nameAr: string | null;
  score: number;
  rank: number;
  correctCount: number;
  answeredCount: number;
  streak: number;
  lastPoints: number | null;
  lastCorrect: boolean | null;
  xpAwarded: number | null;
}

export interface ArenaLobby {
  arenaId: string;
  joinCode: string;
  status: ArenaStatus;
  playerCount: number;
  players: ArenaPlayer[];
}

export interface ArenaLiveOption {
  id: string;
  text: string;
  sortOrder: number;
}

export interface ArenaLiveQuestion {
  arenaId: string;
  id: string;
  index: number;
  total: number;
  questionType: ArenaQuestionType;
  text: string;
  options: ArenaLiveOption[];
  timeLimitSeconds: number;
  points: number;
  startedAtUtc: string;
  endsAtUtc: string;
}

export interface ArenaAnswerCount {
  arenaId: string;
  questionId: string;
  answered: number;
  players: number;
}

export interface ArenaOptionStat {
  optionId: string;
  text: string;
  isCorrect: boolean;
  count: number;
}

export interface ArenaReveal {
  arenaId: string;
  questionId: string;
  index: number;
  total: number;
  text: string;
  correctOptionIds: string[];
  explanation: string | null;
  distribution: ArenaOptionStat[];
  leaderboard: ArenaPlayer[];
  isLast: boolean;
}

export interface ArenaXpAward {
  studentId: string;
  source: XpSource;
  points: number;
  label: string | null;
}

export interface ArenaFinal {
  arenaId: string;
  title: string;
  questionCount: number;
  leaderboard: ArenaPlayer[];
  awards: ArenaXpAward[];
}

export interface ArenaState {
  id: string;
  title: string;
  courseTitle: string;
  groupName: string | null;
  joinCode: string;
  status: ArenaStatus;
  questionCount: number;
  currentQuestionIndex: number;
  isHost: boolean;
  me: ArenaPlayer | null;
  myAnswered: boolean;
  players: ArenaPlayer[];
  question: ArenaLiveQuestion | null;
  reveal: ArenaReveal | null;
  final: ArenaFinal | null;
  serverTimeUtc: string;
}

export interface ArenaAnswerAck {
  accepted: boolean;
  answered: number;
  players: number;
  reason: 'closed' | 'late' | 'duplicate' | null;
}

export interface OpenArena {
  id: string;
  title: string;
  courseTitle: string;
  groupName: string | null;
  status: ArenaStatus;
  playerCount: number;
  joined: boolean;
}

// ---- Results -------------------------------------------------------------

export interface ArenaQuestionResult {
  id: string;
  sortOrder: number;
  text: string;
  answered: number;
  correct: number;
  accuracyPercent: number;
  fastestCorrectMs: number | null;
  distribution: ArenaOptionStat[];
}

export interface ArenaResults {
  id: string;
  title: string;
  courseTitle: string;
  groupName: string | null;
  status: ArenaStatus;
  startedAtUtc: string | null;
  finishedAtUtc: string | null;
  playerCount: number;
  classAccuracyPercent: number | null;
  questions: ArenaQuestionResult[];
  leaderboard: ArenaPlayer[];
}

// ---- XP league -----------------------------------------------------------

export type BadgeCode = 'rookie' | 'veteran' | 'podium' | 'champion' | 'perfect' | 'on_fire' | 'lightning' | 'practice';

export interface XpBadge {
  code: BadgeCode;
  count: number;
  firstEarnedUtc: string;
}

export interface XpEvent {
  source: XpSource;
  points: number;
  label: string | null;
  referenceId: string | null;
  createdAtUtc: string;
}

export interface GroupRank {
  groupId: string;
  groupName: string;
  rank: number;
  members: number;
}

export interface ArenaHistoryItem {
  arenaId: string;
  title: string;
  finishedAtUtc: string | null;
  rank: number;
  players: number;
  score: number;
  correctCount: number;
  questionCount: number;
  xpAwarded: number;
}

export interface StudentXp {
  studentId: string;
  studentName: string;
  studentNameAr: string | null;
  totalXp: number;
  level: number;
  levelFloorXp: number;
  nextLevelXp: number;
  arenasPlayed: number;
  podiumFinishes: number;
  badges: XpBadge[];
  groupRanks: GroupRank[];
  history: ArenaHistoryItem[];
  recent: XpEvent[];
}

export interface LeaderboardEntry {
  studentId: string;
  name: string;
  nameAr: string | null;
  xp: number;
  level: number;
  rank: number;
  arenasPlayed: number;
  isMe: boolean;
}

export interface GroupLeaderboard {
  groupId: string;
  groupName: string;
  courseTitle: string;
  entries: LeaderboardEntry[];
}

/** Emoji per badge — the same in both languages, so it lives with the model. */
export const BADGE_ICONS: Record<BadgeCode, string> = {
  rookie: '🎮',
  veteran: '🎖️',
  podium: '🏅',
  champion: '🏆',
  perfect: '💯',
  on_fire: '🔥',
  lightning: '⚡',
  practice: '🎯',
};

export const XP_SOURCE_ICONS: Record<XpSource, string> = {
  ArenaPlayed: '🎮',
  ArenaCorrect: '✅',
  ArenaPodium: '🏅',
  ArenaChampion: '🏆',
  ArenaPerfect: '💯',
  ArenaStreak: '🔥',
  ArenaFastest: '⚡',
  RematchCompleted: '🎯',
};

/** Kahoot-style option colours/shapes so a projector and a phone agree at a glance. */
export const OPTION_STYLES = [
  { color: '#d9342b', shape: '▲' },
  { color: '#1f6fd1', shape: '◆' },
  { color: '#c9930a', shape: '●' },
  { color: '#1e8f4d', shape: '■' },
  { color: '#7b3fbf', shape: '★' },
  { color: '#0f8a8a', shape: '⬟' },
];
