<script setup lang="ts">
import { palette } from '../theme/tokens';

// Spine colours cycle through the palette; widths and heights vary so the
// shelf reads as hand-stacked rather than a barcode.
const spineColours = [
  palette.leather, palette.greenLeather, palette.brass, palette.info,
  palette.espresso, palette.error, palette.success, palette.warning,
];
const shelves = [
  { y: 46, widths: [10, 8, 12, 10, 9, 11, 8, 12, 9, 10, 11] },
  { y: 88, widths: [9, 11, 8, 12, 10, 9] },
  { y: 130, widths: [12, 9, 10] },
];

function spines(shelf: { y: number; widths: number[] }, row: number) {
  let x = 32;
  return shelf.widths.map((width, index) => {
    const spine = {
      x,
      y: shelf.y + ((index * 5 + row * 3) % 6),
      width,
      height: 36 - ((index * 5 + row * 3) % 6),
      fill: spineColours[(index * 3 + row * 2) % spineColours.length],
    };
    x += width + 2;
    return spine;
  });
}
</script>

<template>
  <svg
    class="hero-art"
    viewBox="0 0 320 220"
    xmlns="http://www.w3.org/2000/svg"
    role="img"
    aria-label="A cozy home library: a full bookshelf, a reading chair with a cat curled on it, a glowing lamp, a steaming teacup and a moonlit window"
  >
    <defs>
      <linearGradient
        id="home-hero-wall"
        x1="0"
        y1="0"
        x2="0"
        y2="1"
      >
        <stop
          offset="0%"
          :stop-color="palette.parchment"
        />
        <stop
          offset="100%"
          :stop-color="palette.agedParchment"
        />
      </linearGradient>
      <radialGradient
        id="home-hero-glow"
        cx="50%"
        cy="35%"
        r="60%"
      >
        <stop
          offset="0%"
          :stop-color="palette.brass"
          stop-opacity="0.55"
        />
        <stop
          offset="100%"
          :stop-color="palette.brass"
          stop-opacity="0"
        />
      </radialGradient>
    </defs>

    <rect
      width="320"
      height="220"
      rx="12"
      fill="url(#home-hero-wall)"
    />
    <rect
      y="180"
      width="320"
      height="40"
      :fill="palette.espresso"
      opacity="0.85"
    />
    <rect
      y="178"
      width="320"
      height="4"
      :fill="palette.espresso"
    />

    <g data-part="window">
      <rect
        x="190"
        y="18"
        width="56"
        height="64"
        rx="26"
        :fill="palette.info"
        opacity="0.9"
      />
      <path
        d="M228 34a11 11 0 1 0 6 18a9 9 0 0 1 -6 -18z"
        :fill="palette.parchment"
      />
      <circle
        cx="204"
        cy="30"
        r="1.6"
        :fill="palette.parchment"
      />
      <circle
        cx="214"
        cy="46"
        r="1.2"
        :fill="palette.parchment"
      />
      <circle
        cx="206"
        cy="62"
        r="1.4"
        :fill="palette.parchment"
      />
      <rect
        x="190"
        y="18"
        width="56"
        height="64"
        rx="26"
        fill="none"
        :stroke="palette.espresso"
        stroke-width="4"
      />
      <line
        x1="218"
        y1="18"
        x2="218"
        y2="82"
        :stroke="palette.espresso"
        stroke-width="3"
      />
    </g>

    <g data-part="bookshelf">
      <rect
        x="20"
        y="36"
        width="150"
        height="144"
        :fill="palette.espresso"
      />
      <rect
        x="26"
        y="42"
        width="138"
        height="132"
        :fill="palette.agedParchment"
      />
      <template
        v-for="(shelf, row) in shelves"
        :key="shelf.y"
      >
        <rect
          v-for="(spine, index) in spines(shelf, row)"
          :key="index"
          :x="spine.x"
          :y="spine.y"
          :width="spine.width"
          :height="spine.height"
          :fill="spine.fill"
        />
        <rect
          x="26"
          :y="shelf.y + 38"
          width="138"
          height="4"
          :fill="palette.espresso"
        />
      </template>
      <rect
        x="104"
        y="136"
        width="50"
        height="9"
        :fill="palette.brass"
      />
      <rect
        x="108"
        y="127"
        width="44"
        height="9"
        :fill="palette.greenLeather"
      />
      <circle
        cx="48"
        cy="160"
        r="9"
        :fill="palette.brass"
        opacity="0.6"
      />
      <rect
        x="70"
        y="148"
        width="14"
        height="20"
        rx="2"
        :fill="palette.leather"
      />
    </g>

    <circle
      class="hero-art__glow"
      cx="262"
      cy="92"
      r="62"
      fill="url(#home-hero-glow)"
    />

    <g data-part="lamp">
      <line
        x1="262"
        y1="62"
        x2="262"
        y2="150"
        :stroke="palette.ink"
        stroke-width="3"
      />
      <path
        d="M244 62 Q262 36 280 62 Z"
        :fill="palette.brass"
        :stroke="palette.warning"
        stroke-width="2"
      />
      <ellipse
        cx="262"
        cy="178"
        rx="14"
        ry="4"
        :fill="palette.ink"
      />
    </g>

    <g data-part="chair">
      <rect
        x="196"
        y="112"
        width="22"
        height="66"
        rx="8"
        :fill="palette.leather"
      />
      <rect
        x="206"
        y="130"
        width="86"
        height="48"
        rx="8"
        :fill="palette.leather"
      />
      <rect
        x="280"
        y="116"
        width="20"
        height="62"
        rx="8"
        :fill="palette.leather"
      />
      <rect
        x="214"
        y="134"
        width="68"
        height="14"
        rx="5"
        :fill="palette.brass"
        opacity="0.9"
      />
      <rect
        x="206"
        y="176"
        width="10"
        height="12"
        :fill="palette.ink"
      />
      <rect
        x="276"
        y="176"
        width="10"
        height="12"
        :fill="palette.ink"
      />
    </g>

    <g data-part="cat">
      <ellipse
        cx="244"
        cy="130"
        rx="17"
        ry="9"
        :fill="palette.espresso"
      />
      <circle
        cx="230"
        cy="126"
        r="7"
        :fill="palette.espresso"
      />
      <path
        d="M225 121l1 -7l5 4zM232 119l4 -6l2 7z"
        :fill="palette.espresso"
      />
      <path
        d="M260 134q10 4 2 8"
        fill="none"
        :stroke="palette.espresso"
        stroke-width="4"
        stroke-linecap="round"
      />
    </g>

    <g data-part="book">
      <path
        d="M176 164 L206 160 L206 176 L176 180 Z"
        :fill="palette.parchment"
        :stroke="palette.espresso"
        stroke-width="1"
      />
      <path
        d="M206 160 L236 164 L236 180 L206 176 Z"
        :fill="palette.parchment"
        :stroke="palette.espresso"
        stroke-width="1"
      />
    </g>

    <!-- Scaled into the gap between the shelf and the chair, on the floor. -->
    <g
      data-part="teacup"
      transform="translate(77.6 36.8) scale(0.8)"
    >
      <path
        d="M118 170h22v6a8 8 0 0 1 -8 8h-6a8 8 0 0 1 -8 -8z"
        :fill="palette.parchment"
        :stroke="palette.fadedInk"
        stroke-width="1.5"
      />
      <path
        d="M140 173h4a4 4 0 0 1 0 8h-4"
        fill="none"
        :stroke="palette.fadedInk"
        stroke-width="1.5"
      />
      <path
        class="hero-art__steam"
        d="M124 164q-4 -6 0 -10q4 -4 0 -9M134 164q-4 -6 0 -10q4 -4 0 -9"
        fill="none"
        :stroke="palette.fadedInk"
        stroke-width="1.5"
        stroke-linecap="round"
        opacity="0.6"
      />
    </g>
  </svg>
</template>

<style scoped>
.hero-art {
  display: block;
  width: 100%;
  height: 100%;
}

.hero-art__glow {
  animation: hero-art-glow 4s ease-in-out infinite alternate;
}

@keyframes hero-art-glow {
  from {
    opacity: 0.7;
  }

  to {
    opacity: 1;
  }
}

@media (prefers-reduced-motion: reduce) {
  .hero-art__glow {
    animation: none;
  }
}
</style>
