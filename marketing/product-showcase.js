// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
(function (root, factory) {
  const showcase = factory();
  if (typeof module === 'object' && module.exports) module.exports = showcase;
  if (!root) return;
  root.PocketVaultShowcase = showcase;
  if (root.document) showcase.mountAll(root.document, root);
})(typeof globalThis === 'object' ? globalThis : this, function () {
  'use strict';

  function createCarouselController(options) {
    const { slideCount, manual = false, onChange = function () {}, intervalMs = 7000,
      reducedMotion = false, setInterval: schedule = setInterval,
      clearInterval: cancel = clearInterval } = options || {};
    if (!Number.isInteger(slideCount) || slideCount < 1) throw new RangeError('slideCount must be a positive integer');
    if (!Number.isFinite(intervalMs) || intervalMs < 1000) throw new RangeError('intervalMs must be at least 1000');
    if (typeof onChange !== 'function') throw new TypeError('onChange must be a function');

    let index = 0;
    let userPaused = manual || reducedMotion === true;
    let timer = null;
    let disposed = false;
    const pauseReasons = new Set();

    function updateIndex(nextIndex, source) {
      if (nextIndex === index) return;
      index = nextIndex;
      onChange(index, source);
    }

    function syncTimer() {
      const shouldRun = !disposed && slideCount > 1 && !userPaused && pauseReasons.size === 0;
      if (shouldRun && timer === null) timer = schedule(function () { updateIndex((index + 1) % slideCount, 'automatic'); }, intervalMs);
      else if (!shouldRun && timer !== null) {
        cancel(timer);
        timer = null;
      }
    }

    function goTo(nextIndex) {
      if (!Number.isInteger(nextIndex) || nextIndex < 0 || nextIndex >= slideCount) throw new RangeError('slide index is outside the carousel');
      updateIndex(nextIndex, 'manual');
    }

    const controller = {
      next() { updateIndex((index + 1) % slideCount, 'manual'); },
      previous() { updateIndex((index - 1 + slideCount) % slideCount, 'manual'); },
      goTo,
      setPauseReason(reason, active) {
        if (typeof reason !== 'string' || reason.length === 0) throw new TypeError('pause reason is required');
        if (active) pauseReasons.add(reason);
        else pauseReasons.delete(reason);
        syncTimer();
      },
      togglePause() {
        userPaused = !userPaused;
        syncTimer();
        return userPaused;
      },
      dispose() {
        disposed = true;
        syncTimer();
      },
      get state() { return { index, userPaused, isRotating: timer !== null }; }
    };

    syncTimer();
    return controller;
  }

  function mountCarousel(root, view) {
    const slides = Array.from(root.querySelectorAll('[data-showcase-slide]'));
    if (slides.length === 0) return null;

    const previous = root.querySelector('[data-showcase-previous]');
    const next = root.querySelector('[data-showcase-next]');
    const toggle = root.querySelector('[data-showcase-toggle]');
    const counter = root.querySelector('[data-showcase-counter]');
    const status = root.querySelector('[data-showcase-status]');
    const dots = Array.from(root.querySelectorAll('[data-showcase-dot]'));
    const dotsGroup = root.querySelector('[data-showcase-dots]');
    const controls = root.querySelector('[data-showcase-controls]');
    const reducedMotion = Boolean(view.matchMedia && view.matchMedia('(prefers-reduced-motion: reduce)').matches);
    const intervalMs = Number(root.dataset.interval) || 7000;

    if (slides.length < 2) {
      if (controls) controls.hidden = true;
      return null;
    }

    root.dataset.enhanced = 'true';
    if (controls) controls.hidden = false;
    if (dotsGroup) dotsGroup.hidden = false;
    // Com JavaScript todas as capturas ficam empilhadas e a transição é feita por opacidade;
    // sem JavaScript só a primeira é visível (as restantes mantêm `hidden` no HTML).
    slides.forEach(function (slide) { slide.hidden = false; slide.removeAttribute('loading'); });

    let shown = null;
    function render(index, source) {
      // Sentido da troca (seguinte ou anterior), só para o CSS saber de que lado entra a captura; a primeira não desliza.
      const n = slides.length;
      const enter = shown === null ? null
        : index === (shown + 1) % n ? 'next'
          : index === (shown - 1 + n) % n ? 'previous'
            : index > shown ? 'next' : 'previous';
      shown = index;
      root.dataset.showcaseIndex = String(index);
      if (root.style && root.style.setProperty) root.style.setProperty('--showcase-i', String(index));
      slides.forEach(function (slide, slideIndex) {
        const active = slideIndex === index;
        if (active) slide.setAttribute('data-active', '');
        else slide.removeAttribute('data-active');
        if (active && enter) slide.setAttribute('data-enter', enter);
        else slide.removeAttribute('data-enter');
        slide.setAttribute('aria-hidden', active ? 'false' : 'true');
        if (slide.tagName !== 'IMG') slide.setAttribute('aria-label', `${root.dataset.slideLabel} ${slideIndex + 1} ${root.dataset.separatorLabel} ${slides.length}`);
      });
      dots.forEach(function (dot, dotIndex) {
        if (dotIndex === index) dot.setAttribute('aria-current', 'true');
        else dot.removeAttribute('aria-current');
      });
      if (counter) counter.textContent = `${index + 1} / ${slides.length}`;
      if (source === 'manual' && status) {
        const title = slides[index].dataset.title || '';
        status.textContent = `${root.dataset.slideLabel} ${index + 1} ${root.dataset.separatorLabel} ${slides.length}: ${title}`;
      }
    }

    const carousel = createCarouselController({
      slideCount: slides.length,
      manual: root.hasAttribute?.('data-showcase-manual') ?? false,
      intervalMs,
      reducedMotion,
      onChange: render,
      setInterval: function (callback, delay) { return view.setInterval(callback, delay); },
      clearInterval: function (handle) { return view.clearInterval(handle); }
    });

    function syncToggleLabel() {
      if (!toggle) return;
      const paused = carousel.state.userPaused;
      toggle.setAttribute('aria-label', paused ? toggle.dataset.playLabel : toggle.dataset.pauseLabel);
      toggle.setAttribute('aria-pressed', String(paused));
      const pauseIcon = toggle.querySelector('[data-icon-pause]');
      const playIcon = toggle.querySelector('[data-icon-play]');
      if (pauseIcon) pauseIcon.hidden = paused;
      if (playIcon) playIcon.hidden = !paused;
      const label = toggle.querySelector('[data-toggle-label]');
      if (label) label.textContent = paused ? toggle.dataset.resumeText : toggle.dataset.pauseText;
    }

    if (previous) previous.addEventListener('click', function () { carousel.previous(); });
    if (next) next.addEventListener('click', function () { carousel.next(); });
    if (toggle) toggle.addEventListener('click', function () { carousel.togglePause(); syncToggleLabel(); });
    dots.forEach(function (dot, index) { dot.addEventListener('click', function () { carousel.goTo(index); }); });

    dotsGroup?.addEventListener('keydown', function (event) {
      if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
      event.preventDefault();
      if (event.key === 'ArrowLeft') carousel.previous();
      else carousel.next();
      dots[carousel.state.index]?.focus();
    });

    // Deslizar com o dedo (ou arrastar) muda de imagem; o limiar evita toques acidentais.
    const stage = root.querySelector('.showcase-images');
    if (stage) {
      let startX = null;
      stage.addEventListener('pointerdown', function (event) { startX = event.clientX; });
      stage.addEventListener('pointerup', function (event) {
        if (startX === null) return;
        const delta = event.clientX - startX;
        startX = null;
        if (Math.abs(delta) < 40) return;
        if (delta < 0) carousel.next();
        else carousel.previous();
      });
      stage.addEventListener('pointercancel', function () { startX = null; });
    }

    root.addEventListener('pointerenter', function () { carousel.setPauseReason('hover', true); });
    root.addEventListener('pointerleave', function () { carousel.setPauseReason('hover', false); });
    root.addEventListener('focusin', function () { carousel.setPauseReason('focus', true); });
    root.addEventListener('focusout', function (event) {
      if (!root.contains(event.relatedTarget)) carousel.setPauseReason('focus', false);
    });

    const motionQuery = view.matchMedia && view.matchMedia('(prefers-reduced-motion: reduce)');
    if (motionQuery && motionQuery.addEventListener) {
      motionQuery.addEventListener('change', function (event) { carousel.setPauseReason('motion', event.matches); });
    }
    if (view.document && view.document.addEventListener) {
      view.document.addEventListener('visibilitychange', function () { carousel.setPauseReason('hidden-document', view.document.hidden); });
      carousel.setPauseReason('hidden-document', view.document.hidden);
    }
    if (typeof view.IntersectionObserver === 'function') {
      const observer = new view.IntersectionObserver(function (entries) {
        carousel.setPauseReason('offscreen', !entries.some(function (entry) { return entry.isIntersecting; }));
      });
      observer.observe(root);
    }

    render(0, 'initial');
    syncToggleLabel();
    return carousel;
  }

  function mountAll(document, view) {
    return Array.from(document.querySelectorAll('[data-product-showcase]'))
      .map(function (root) { return mountCarousel(root, view); });
  }

  return { createCarouselController, mountCarousel, mountAll };
});
