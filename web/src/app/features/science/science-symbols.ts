import { caretInsideMath } from './math-text';

/**
 * One key of the symbol keyboard. `tex` is LaTeX (typeset by KaTeX, `\ce{…}` = chemistry) and
 * gets `$…$` around it unless the caret is already inside a formula; `text` is inserted as is.
 * `‸` marks where the caret lands — and where a selection is wrapped (select "x+1", press √).
 */
export interface SymbolKey {
  label: string;
  tex?: string;
  text?: string;
}

export type SymbolGroupId = 'math' | 'functions' | 'geometry' | 'greek' | 'chem' | 'bio' | 'physics';

export const CARET = '‸';

export const SYMBOL_GROUPS: { id: SymbolGroupId; keys: SymbolKey[] }[] = [
  {
    id: 'math',
    keys: [
      { label: 'a⁄b', tex: '\\frac{‸}{}' }, { label: 'x²', tex: '^{2}' }, { label: 'xⁿ', tex: '^{‸}' },
      { label: 'xₙ', tex: '_{‸}' }, { label: '√', tex: '\\sqrt{‸}' }, { label: 'ⁿ√', tex: '\\sqrt[‸]{}' },
      { label: '|x|', tex: '\\left|‸\\right|' }, { label: '( )', tex: '\\left(‸\\right)' },
      { label: '×', tex: '\\times ' }, { label: '÷', tex: '\\div ' }, { label: '±', tex: '\\pm ' },
      { label: '≠', tex: '\\neq ' }, { label: '≤', tex: '\\leq ' }, { label: '≥', tex: '\\geq ' },
      { label: '≈', tex: '\\approx ' }, { label: '∞', tex: '\\infty ' }, { label: 'π', tex: '\\pi ' },
      { label: '°', tex: '^{\\circ}' }, { label: '%', tex: '\\%' }, { label: '→', tex: '\\to ' },
      { label: '⇒', tex: '\\Rightarrow ' }, { label: '⇔', tex: '\\Leftrightarrow ' },
    ],
  },
  {
    id: 'functions',
    keys: [
      { label: 'f(x)=', tex: 'f(x)=‸' }, { label: 'sin', tex: '\\sin(‸)' }, { label: 'cos', tex: '\\cos(‸)' },
      { label: 'tan', tex: '\\tan(‸)' }, { label: 'sin⁻¹', tex: '\\sin^{-1}(‸)' }, { label: 'logₐ', tex: '\\log_{‸}' },
      { label: 'ln', tex: '\\ln(‸)' }, { label: 'eˣ', tex: 'e^{‸}' }, { label: 'lim', tex: '\\lim_{x \\to ‸}' },
      { label: 'Σ', tex: '\\sum_{i=1}^{n} ‸' }, { label: '∏', tex: '\\prod_{i=1}^{n} ‸' },
      { label: '∫', tex: '\\int ‸ \\,dx' }, { label: '∫ₐᵇ', tex: '\\int_{‸}^{} \\,dx' },
      { label: 'd⁄dx', tex: '\\frac{d}{dx}‸' }, { label: 'dy⁄dx', tex: '\\frac{dy}{dx}' }, { label: '∂', tex: '\\partial ' },
      { label: 'x̄', tex: '\\bar{‸}' }, { label: 'n!', tex: '‸!' }, { label: 'ⁿCᵣ', tex: '\\binom{‸}{}' },
      { label: '[ ]', tex: '\\begin{pmatrix} ‸ &  \\\\  &  \\end{pmatrix}' },
      { label: '{ ⋮', tex: '\\begin{cases} ‸ \\\\  \\end{cases}' },
    ],
  },
  {
    id: 'geometry',
    keys: [
      { label: '∠', tex: '\\angle ' }, { label: '△', tex: '\\triangle ' }, { label: '∥', tex: '\\parallel ' },
      { label: '⊥', tex: '\\perp ' }, { label: '≅', tex: '\\cong ' }, { label: '∼', tex: '\\sim ' },
      { label: 'A͞B', tex: '\\overline{‸}' }, { label: 'A⃗B', tex: '\\overrightarrow{‸}' }, { label: 'v⃗', tex: '\\vec{‸}' },
      { label: '⌢', tex: '\\overset{\\frown}{‸}' },
      { label: '∈', tex: '\\in ' }, { label: '∉', tex: '\\notin ' }, { label: '⊂', tex: '\\subset ' },
      { label: '∪', tex: '\\cup ' }, { label: '∩', tex: '\\cap ' }, { label: '∅', tex: '\\emptyset ' },
      { label: 'ℝ', tex: '\\mathbb{R}' }, { label: 'ℤ', tex: '\\mathbb{Z}' }, { label: 'ℕ', tex: '\\mathbb{N}' },
      { label: '∀', tex: '\\forall ' }, { label: '∃', tex: '\\exists ' }, { label: '∴', tex: '\\therefore ' },
    ],
  },
  {
    id: 'greek',
    keys: [
      'alpha', 'beta', 'gamma', 'delta', 'epsilon', 'theta', 'lambda', 'mu', 'nu', 'rho', 'sigma', 'tau',
      'phi', 'omega', 'Delta', 'Sigma', 'Phi', 'Omega',
    ].map((name, i) => ({ label: 'αβγδεθλμνρστφωΔΣΦΩ'[i], tex: `\\${name} ` })),
  },
  {
    id: 'chem',
    keys: [
      { label: 'H₂O…', tex: '\\ce{‸}' }, { label: 'A → B', tex: '\\ce{‸ -> }' }, { label: 'A ⇌ B', tex: '\\ce{‸ <=> }' },
      { label: '→ Δ', tex: '\\ce{‸ ->[\\Delta] }' }, { label: '→ cat.', tex: '\\ce{‸ ->[cat.] }' },
      { label: 'X²⁺', tex: '\\ce{‸^{2+}}' }, { label: 'X⁻', tex: '\\ce{‸^{-}}' }, { label: '¹⁴₆C', tex: '\\ce{^{‸}_{}X}' },
      { label: '↑ gas', tex: '\\ce{‸ ^}' }, { label: '↓ ppt', tex: '\\ce{‸ v}' },
      { label: '(s)', text: '(s)' }, { label: '(l)', text: '(l)' }, { label: '(g)', text: '(g)' }, { label: '(aq)', text: '(aq)' },
      { label: 'C=C', tex: '\\ce{‸=}' }, { label: 'C≡C', tex: '\\ce{‸#}' },
      { label: 'ΔH', tex: '\\Delta H' }, { label: 'mol/L', tex: '\\pu{‸ mol/L}' }, { label: '°C', tex: '\\pu{‸ ^\\circ C}' },
      { label: 'pH', tex: '\\mathrm{pH}' }, { label: 'Kₐ', tex: 'K_{a}' }, { label: 'e⁻', tex: '\\ce{e-}' },
      { label: 'H₂SO₄', tex: '\\ce{H2SO4}' }, { label: 'CO₂', tex: '\\ce{CO2}' }, { label: 'NH₃', tex: '\\ce{NH3}' },
      { label: 'CH₄', tex: '\\ce{CH4}' }, { label: 'NaCl', tex: '\\ce{NaCl}' },
    ],
  },
  {
    id: 'bio',
    keys: [
      { label: 'C₆H₁₂O₆', tex: '\\ce{C6H12O6}' },
      { label: 'respiration', tex: '\\ce{C6H12O6 + 6O2 -> 6CO2 + 6H2O + ATP}' },
      { label: 'photosynthesis', tex: '\\ce{6CO2 + 6H2O ->[light] C6H12O6 + 6O2}' },
      { label: 'ATP → ADP', tex: '\\ce{ATP -> ADP + P_i}' }, { label: 'NAD⁺', tex: '\\ce{NAD+}' }, { label: 'NADH', tex: '\\ce{NADH}' },
      { label: 'A=T', tex: '\\ce{A=T}' }, { label: 'G≡C', tex: '\\ce{G#C}' }, { label: "5'→3'", tex: "5' \\to 3'" },
      { label: 'amino acid', tex: '\\ce{H2N-CHR-COOH}' }, { label: 'peptide', tex: '\\ce{-CO-NH-}' },
      { label: '–COOH', tex: '\\ce{-COOH}' }, { label: '–NH₂', tex: '\\ce{-NH2}' }, { label: '–OH', tex: '\\ce{-OH}' },
      { label: 'PO₄³⁻', tex: '\\ce{PO4^3-}' }, { label: 'ΔG', tex: '\\Delta G' },
      { label: '♂', text: '♂' }, { label: '♀', text: '♀' }, { label: '×', text: ' × ' },
      { label: 'μm', tex: '\\pu{‸ \\mu m}' }, { label: 'nm', tex: '\\pu{‸ nm}' },
    ],
  },
  {
    id: 'physics',
    keys: [
      { label: 'F⃗', tex: '\\vec{F}' }, { label: 'Δx', tex: '\\Delta x' }, { label: '×10ⁿ', tex: '\\times 10^{‸}' },
      { label: 'm/s', tex: '\\pu{‸ m/s}' }, { label: 'm/s²', tex: '\\pu{‸ m/s^2}' }, { label: 'N', tex: '\\pu{‸ N}' },
      { label: 'J', tex: '\\pu{‸ J}' }, { label: 'W', tex: '\\pu{‸ W}' }, { label: 'Ω', tex: '\\pu{‸ \\Omega}' },
      { label: 'V', tex: '\\pu{‸ V}' }, { label: 'A', tex: '\\pu{‸ A}' }, { label: 'Hz', tex: '\\pu{‸ Hz}' },
      { label: 'kg·m²', tex: '\\pu{‸ kg.m^2}' }, { label: 'λ', tex: '\\lambda ' }, { label: 'ρ', tex: '\\rho ' },
      { label: '½mv²', tex: '\\frac{1}{2}mv^{2}' }, { label: 'θ', tex: '\\theta ' },
    ],
  },
];

export interface Insertion {
  text: string;
  caret: number;
}

/**
 * Types a palette key into `text` at the selection. A LaTeX key opens its own `$…$` only when
 * the caret is outside a formula, and leaves the caret INSIDE the closing `$` — so the next
 * key extends the same formula instead of starting another (`$\alpha$$\beta$` would read as a
 * display formula).
 */
export function insertSymbol(text: string, selectionStart: number, selectionEnd: number, key: SymbolKey): Insertion {
  const start = Math.max(0, Math.min(selectionStart, text.length));
  const end = Math.max(start, Math.min(selectionEnd, text.length));
  const selected = text.slice(start, end);

  let snippet = key.tex ?? key.text ?? '';
  const markerAt = snippet.indexOf(CARET);
  let caretInSnippet: number;
  if (markerAt >= 0) {
    snippet = snippet.replace(CARET, selected);
    caretInSnippet = markerAt + selected.length;
  } else {
    snippet = selected + snippet;
    caretInSnippet = snippet.length;
  }

  if (key.tex !== undefined && !caretInsideMath(text, start)) {
    snippet = `$${snippet}$`;
    caretInSnippet += 1;
  }
  return { text: text.slice(0, start) + snippet + text.slice(end), caret: start + caretInSnippet };
}
