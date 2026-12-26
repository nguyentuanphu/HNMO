// The map of the live view: the game's own picture of the map with the places of the character, monsters, drops and others (i311).

import { liveGamePictureUrl, type LiveLanguage } from './liveItemArt.js';

export interface LiveMapEntity {
  kind: 'player' | 'monster' | 'drop';
  x: number;
  y: number;
  nameEn?: string;
  nameVi?: string;
}

export interface LiveMapState {
  mapNumber: number;
  mapNameEn: string;
  mapNameVi: string;
  heroX: number;
  heroY: number;
  entities: readonly LiveMapEntity[];
  /** The square in which the auto play looks for monsters. */
  hunting?: { x: number; y: number; range: number } | null;
}

export interface LiveMapView {
  root: HTMLElement;
  update: (state: LiveMapState, season: string, lang: LiveLanguage) => void;
}

const MAP_CELLS = 256;
const COLORS: Readonly<Record<LiveMapEntity['kind'] | 'hero' | 'hunting', string>> = {
  hero: '#ffd76a',
  player: '#ffffff',
  monster: '#ff6a5e',
  drop: '#6ce6c4',
  hunting: '#8fb4ff',
};

/** Where a cell lies on the game's map picture, in parts of its width and height: the picture shows y to the right and x downwards. */
export function liveMapPlace(x: number, y: number): { left: number; top: number } {
  const part = (cell: number) => (Math.max(0, Math.min(MAP_CELLS - 1, cell)) + 0.5) / MAP_CELLS;
  return { left: part(y), top: part(x) };
}

export function createLiveMap(): LiveMapView {
  const root = document.createElement('div');
  root.className = 'hnmo-live-map';
  const title = document.createElement('h3');
  const frame = document.createElement('div');
  frame.className = 'hnmo-live-map-frame';
  const picture = document.createElement('img');
  picture.className = 'hnmo-live-map-picture';
  picture.alt = '';
  const canvas = document.createElement('canvas');
  canvas.className = 'hnmo-live-map-points';
  canvas.width = 640;
  canvas.height = 640;
  frame.append(picture, canvas);
  const noPicture = document.createElement('p');
  noPicture.hidden = true;
  const legend = document.createElement('ul');
  legend.className = 'hnmo-live-map-legend';
  root.append(title, frame, noPicture, legend);

  let shownPicture = '';
  picture.addEventListener('error', () => {
    picture.hidden = true;
    noPicture.hidden = false;
  });

  return {
    root,
    update(state, season, lang) {
      const tx = (en: string, vi: string) => (lang === 'vi' ? vi : en);
      title.textContent = `${tx(state.mapNameEn, state.mapNameVi)} (${state.heroX}, ${state.heroY})`;
      canvas.setAttribute('role', 'img');
      canvas.setAttribute('aria-label', title.textContent);
      noPicture.textContent = tx('The game has no picture of this map.', 'Game không có hình của bản đồ này.');
      const url = liveGamePictureUrl(`map_${state.mapNumber}.webp`, season);
      if (url !== shownPicture) {
        shownPicture = url;
        picture.hidden = false;
        noPicture.hidden = true;
        picture.src = url;
      }

      const count = (kind: LiveMapEntity['kind']) => state.entities.filter(entity => entity.kind === kind).length;
      legend.replaceChildren();
      const rows: ReadonlyArray<[keyof typeof COLORS, string]> = [
        ['hero', tx('Your character', 'Nhân vật của bạn')],
        ['monster', `${tx('Monsters', 'Quái')}: ${count('monster')}`],
        ['drop', `${tx('Items on the ground', 'Đồ dưới đất')}: ${count('drop')}`],
        ['player', `${tx('Other players', 'Người chơi khác')}: ${count('player')}`],
        ...(state.hunting ? [['hunting', tx('Where it looks for monsters', 'Vùng săn quái')] as [keyof typeof COLORS, string]] : []),
      ];
      for (const [kind, text] of rows) {
        const row = document.createElement('li');
        const color = document.createElement('span');
        color.className = 'hnmo-live-map-color';
        color.style.background = COLORS[kind];
        const label = document.createElement('span');
        label.textContent = text;
        row.append(color, label);
        legend.append(row);
      }

      const pen = canvas.getContext('2d');
      if (!pen) return;
      pen.clearRect(0, 0, canvas.width, canvas.height);
      const point = (x: number, y: number, radius: number, color: string) => {
        const place = liveMapPlace(x, y);
        pen.beginPath();
        pen.arc(place.left * canvas.width, place.top * canvas.height, radius, 0, Math.PI * 2);
        pen.fillStyle = color;
        pen.fill();
        pen.lineWidth = 2;
        pen.strokeStyle = '#000000';
        pen.stroke();
      };
      if (state.hunting) {
        const { x, y, range } = state.hunting;
        const cell = canvas.width / MAP_CELLS;
        const side = (2 * range + 1) * cell;
        pen.lineWidth = 3;
        pen.strokeStyle = COLORS.hunting;
        pen.strokeRect((y - range) * cell, (x - range) * cell, side, side);
      }
      for (const entity of state.entities) point(entity.x, entity.y, 6, COLORS[entity.kind]);
      point(state.heroX, state.heroY, 10, COLORS.hero);
    },
  };
}
