// Leaf module for Season 9 fallback shadow-root styles so rml.ts does not import seasonNineLook.ts (avoiding a cycle through hnmoPanel.ts).

import { currentSeason } from '../dataRoot.js';

const S9_ART_BASE = '/data/Interface/RmlUi/themes/s9/art';

/** Shadow-root bronze/crimson Season 9 frame overrides for RML windows lacking a dedicated themes/s9/ file. */
export const S9_FALLBACK_WINDOW_CSS = `
#panel, .hnmo-s9-shadow-panel {
  background-color: #16100c !important;
  background-image: url("__S9_ART__/panel_scrim_s9.png") !important;
  background-size: 100% 100% !important;
  background-repeat: no-repeat !important;
  border: 1px solid #8a6d3b !important;
  box-shadow: inset 0 0 0 1px rgba(212, 175, 110, 0.35), inset 0 0 0 2px #5e4724, 0 4px 16px rgba(0, 0, 0, 0.65) !important;
  color: #e6dcc8 !important;
}
/* Hide old legacy/modern stone frames inside the single Season 9 bronze frame (keep #frame flow height). */
#panel > #back,
#panel > #frame > #box_top,
#panel > #frame > #box_bottom,
#panel > #frame > .box-strip,
#panel > .msg-frame,
#panel > .frame,
#panel > .bg,
#panel > #frame_up,
#panel > #frame_down,
#panel > .frame-middles,
#panel > .frame-middle {
  background: none !important;
  background-image: none !important;
  border: 0 !important;
  box-shadow: none !important;
}
/* The close cross of the frame goes with the frame; #btn_exit stays as the only one. */
#panel[data-model="chat_command"] > .frame-piece {
  display: none !important;
}
#panel[data-model="chat_command"] {
  box-sizing: border-box !important;
}
#panel #cc_empty {
  left: 16px !important;
  right: 16px !important;
  width: auto !important;
  white-space: normal !important;
  overflow-wrap: break-word !important;
}
#panel > #frame > #box_top,
#panel > #frame > #box_bottom,
#panel > #frame > .box-strip {
  visibility: hidden !important;
}
#panel > .hnmo-title-banner {
  top: 4px !important;
  left: 6px !important;
  right: 6px !important;
  height: 28px !important;
  background-color: transparent !important;
  background-image: url("__S9_ART__/header_plate_s9.png") !important;
  background-size: 100% 100% !important;
  background-repeat: no-repeat !important;
  border: 0 !important;
  box-shadow: none !important;
}
#panel > .lines > .line,
#panel > .s9-lines > .line,
#panel > .frame-middles {
  display: none !important;
}
#panel :is(.title, .panel-title, .dialog-title, #title, .hnmo-title) {
  color: #ffe0a0 !important;
}
#panel :is(.box-line, .hnmo-note, .hnmo-muted, .muted, .text-muted) {
  color: #c8c0b0 !important;
}
#panel :is(button, .btn, .dialog-btn, .box-btn, .entry-btn, .menu-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px):not(.nq-more-up):not(.nq-more-down) {
  color: #f0e2c0 !important;
  background-color: transparent !important;
  background-image: url("__S9_ART__/btn_plate_s9.png") !important;
  background-size: 100% 100% !important;
  background-repeat: no-repeat !important;
  border: 1px solid #9e7a43 !important;
  box-shadow: none !important;
}
#panel :is(button, .btn, .dialog-btn, .box-btn, .entry-btn, .menu-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px):not(.nq-more-up):not(.nq-more-down):hover:not(:disabled) {
  color: #ffffff !important;
  filter: brightness(1.16) !important;
}
#panel :is(button, .btn, .dialog-btn, .box-btn, .entry-btn, .menu-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px):not(.nq-more-up):not(.nq-more-down):active:not(:disabled) {
  filter: brightness(0.92) !important;
}
/* Short landscape phone (e.g. 844x390): keep title, close button, and footer/last line inside viewport. */
@media (max-height: 480px) {
  #panel.hnmo-panel {
    top: 6px !important;
    max-height: calc(100dvh - 12px) !important;
    overflow-y: auto !important;
  }
  #panel.hnmo-panel .hnmo-content {
    padding: 36px 14px 10px 14px !important;
  }
  #panel.hnmo-panel :is(.hnmo-scroll, .hnmo-scroll-mid, .hnmo-scroll-low, .pr-scroll) {
    max-height: calc(100dvh - 130px) !important;
    overflow-y: auto !important;
  }
  #panel.hnmo-panel .hnmo-footer {
    margin-top: 4px !important;
    padding-bottom: 4px !important;
  }
  #panel.hnmo-panel .hnmo-title {
    top: 8px !important;
  }
  #panel.hnmo-panel .hnmo-close {
    top: 6px !important;
    right: 8px !important;
  }
  #panel[data-kind] {
    max-height: calc(100dvh - 12px) !important;
    overflow-y: auto !important;
  }
}
`;

/** Applies Season 9 bronze/crimson art overrides to an RML shadow root that lacks its own GFx frame. */
export function applySeasonNineArtStyle(root: ParentNode & { appendChild(node: Node): Node }, css: string): void {
  if (currentSeason() !== 's9') return;
  const existing = root.querySelector('style[data-s9-art]');
  if (existing) return;
  const style = document.createElement('style');
  style.setAttribute('data-s9-art', '');
  style.textContent = css.replace(/__S9_ART__/g, S9_ART_BASE);
  root.appendChild(style);
}
