import { Injectable, signal } from '@angular/core';

/*
 * Minimal ambient typings for the Web Speech API — not in the standard TS DOM lib.
 * Chrome/Edge expose webkitSpeechRecognition; Safari 14.5+ likewise. Firefox: none
 * (the service reports supported=false and the UI hides the mic).
 */
interface SpeechRecognitionAlternativeLike { transcript: string }
interface SpeechRecognitionResultLike {
  isFinal: boolean;
  0: SpeechRecognitionAlternativeLike;
}
interface SpeechRecognitionEventLike {
  resultIndex: number;
  results: { length: number; [index: number]: SpeechRecognitionResultLike };
}
interface SpeechRecognitionErrorEventLike { error: string }
interface SpeechRecognitionLike {
  lang: string;
  continuous: boolean;
  interimResults: boolean;
  onresult: ((event: SpeechRecognitionEventLike) => void) | null;
  onerror: ((event: SpeechRecognitionErrorEventLike) => void) | null;
  onend: (() => void) | null;
  start(): void;
  stop(): void;
  abort(): void;
}

function recognitionCtor(): (new () => SpeechRecognitionLike) | null {
  const w = window as unknown as Record<string, unknown>;
  // ?? null: with neither global present the lookup yields undefined, and the
  // `!== null` support check must not be fooled by it.
  return ((w['SpeechRecognition'] ?? w['webkitSpeechRecognition']) ?? null) as (new () => SpeechRecognitionLike) | null;
}

/**
 * Dictation via the browser's Web Speech API. One utterance per start(): interim
 * text streams into `interim`, the final transcript is delivered to the callback,
 * and recognition auto-stops on silence (or via stop()).
 */
@Injectable({ providedIn: 'root' })
export class SpeechService {
  readonly supported = signal(recognitionCtor() !== null);
  readonly listening = signal(false);
  readonly interim = signal('');
  /** Set on failure: 'denied' | 'no-speech' | 'error'. Cleared on the next start. */
  readonly error = signal<'denied' | 'no-speech' | 'error' | null>(null);

  private recognition: SpeechRecognitionLike | null = null;

  /** Start one dictation. `lang` is a BCP-47 tag (e.g. 'ar-EG', 'en-US'). */
  start(lang: string, onFinal: (transcript: string) => void): void {
    const ctor = recognitionCtor();
    if (!ctor || this.listening()) return;

    this.error.set(null);
    this.interim.set('');

    const recognition = new ctor();
    this.recognition = recognition;
    recognition.lang = lang;
    recognition.continuous = false;
    recognition.interimResults = true;

    recognition.onresult = (event) => {
      let interim = '';
      let final = '';
      for (let i = event.resultIndex; i < event.results.length; i++) {
        const result = event.results[i];
        if (result.isFinal) final += result[0].transcript;
        else interim += result[0].transcript;
      }
      if (interim) this.interim.set(interim);
      if (final) {
        this.interim.set('');
        onFinal(final.trim());
      }
    };

    recognition.onerror = (event) => {
      this.error.set(
        event.error === 'not-allowed' || event.error === 'service-not-allowed' ? 'denied'
        : event.error === 'no-speech' ? 'no-speech'
        : event.error === 'aborted' ? null
        : 'error');
    };

    recognition.onend = () => {
      // Fires after results/errors, including silence timeouts — single cleanup point.
      this.listening.set(false);
      this.interim.set('');
      this.recognition = null;
    };

    this.listening.set(true);
    try {
      recognition.start();
    } catch {
      // start() throws if called while another instance is active (e.g. rapid taps).
      this.listening.set(false);
      this.recognition = null;
    }
  }

  /** Stop and keep whatever was recognized so far (final result still delivered). */
  stop(): void {
    this.recognition?.stop();
  }

  /** Stop and discard (used when leaving the page mid-dictation). */
  abort(): void {
    this.recognition?.abort();
    // The service is a root singleton: a stale error must not greet the user
    // on their next visit to the page.
    this.error.set(null);
  }
}
