// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
const test = require('node:test');
const assert = require('node:assert/strict');
const { createCarouselController, mountCarousel } = require('../product-showcase.js');

function fakeTimers() {
  let callback = null;
  let clears = 0;
  return {
    setInterval(fn, delay) { callback = fn; this.delay = delay; return callback; },
    clearInterval(handle) { if (handle === callback) callback = null; clears++; },
    tick() { assert.ok(callback, 'carousel timer should be running'); callback(); },
    get running() { return callback !== null; },
    get clears() { return clears; }
  };
}

class FakeElement {
  constructor(dataset = {}, children = {}) {
    this.dataset = dataset;
    this.style = { props: {}, setProperty(name, value) { this.props[name] = value; } };
    this.children = children;
    this.attributes = {};
    this.listeners = {};
    this.hidden = false;
    this.textContent = '';
  }
  querySelector(selector) { return this.children[selector] || null; }
  querySelectorAll(selector) { return this.children[selector] || []; }
  addEventListener(name, callback) { (this.listeners[name] ||= []).push(callback); }
  emit(name, event = {}) { for (const callback of this.listeners[name] || []) callback(event); }
  click() { this.emit('click'); }
  setAttribute(name, value) { this.attributes[name] = value; }
  removeAttribute(name) { delete this.attributes[name]; }
  get active() { return 'data-active' in this.attributes; }
  contains(target) { return target === this || target?.insideRoot === true; }
}

function carouselFixture(reducedMotion = false) {
  const slides = ['Entries', 'Folders', 'Notes'].map(title => new FakeElement({ title }));
  const dots = [new FakeElement(), new FakeElement(), new FakeElement()];
  const pauseIcon = new FakeElement();
  const playIcon = new FakeElement();
  const toggleText = new FakeElement();
  const toggle = new FakeElement({
    pauseLabel: 'Pause slideshow', playLabel: 'Resume slideshow',
    pauseText: 'Pause', resumeText: 'Resume'
  }, { '[data-icon-pause]': pauseIcon, '[data-icon-play]': playIcon, '[data-toggle-label]': toggleText });
  const previous = new FakeElement();
  const next = new FakeElement();
  const counter = new FakeElement();
  const status = new FakeElement();
  const controls = new FakeElement();
  controls.hidden = true;
  const dotsGroup = new FakeElement();
  dotsGroup.hidden = true;
  const root = new FakeElement({ interval: '6000', slideLabel: 'Screen', separatorLabel: 'of' }, {
    '[data-showcase-slide]': slides,
    '[data-showcase-dot]': dots,
    '[data-showcase-previous]': previous,
    '[data-showcase-next]': next,
    '[data-showcase-toggle]': toggle,
    '[data-showcase-counter]': counter,
    '[data-showcase-status]': status,
    '[data-showcase-controls]': controls,
    '[data-showcase-dots]': dotsGroup
  });
  const view = {
    document: { hidden: false, addEventListener() {} },
    matchMedia: () => ({ matches: reducedMotion, addEventListener() {} })
  };
  return { root, view, slides, dots, toggle, previous, next, counter, status, controls, dotsGroup };
}

test('rotates automatically and wraps to the first slide', () => {
  const timers = fakeTimers();
  const changes = [];
  const carousel = createCarouselController({
    slideCount: 3,
    intervalMs: 6000,
    onChange: (index, source) => changes.push([index, source]),
    setInterval: timers.setInterval.bind(timers),
    clearInterval: timers.clearInterval.bind(timers)
  });

  assert.equal(timers.running, true);
  assert.equal(timers.delay, 6000);
  timers.tick();
  timers.tick();
  timers.tick();
  assert.deepEqual(changes, [[1, 'automatic'], [2, 'automatic'], [0, 'automatic']]);
  carousel.dispose();
  assert.equal(timers.running, false);
});

test('pauses for focus and hover and resumes only after both leave', () => {
  const timers = fakeTimers();
  const carousel = createCarouselController({
    slideCount: 2,
    setInterval: timers.setInterval.bind(timers),
    clearInterval: timers.clearInterval.bind(timers)
  });

  carousel.setPauseReason('focus', true);
  carousel.setPauseReason('hover', true);
  assert.equal(timers.running, false);
  carousel.setPauseReason('focus', false);
  assert.equal(timers.running, false);
  carousel.setPauseReason('hover', false);
  assert.equal(timers.running, true);
  carousel.dispose();
});

test('manual navigation wraps and identifies the change as manual', () => {
  const changes = [];
  const carousel = createCarouselController({ slideCount: 3, onChange: (index, source) => changes.push([index, source]) });
  carousel.previous();
  carousel.next();
  carousel.goTo(2);

  assert.deepEqual(changes, [[2, 'manual'], [0, 'manual'], [2, 'manual']]);
  assert.throws(() => carousel.goTo(3), RangeError);
  carousel.dispose();
});

test('does not start automatically for reduced motion, but keeps manual navigation', () => {
  const timers = fakeTimers();
  const changes = [];
  const carousel = createCarouselController({
    slideCount: 2,
    reducedMotion: true,
    onChange: (index, source) => changes.push([index, source]),
    setInterval: timers.setInterval.bind(timers),
    clearInterval: timers.clearInterval.bind(timers)
  });

  assert.equal(timers.running, false);
  carousel.next();
  assert.deepEqual(changes, [[1, 'manual']]);
  carousel.dispose();
});

test('single slide does not create an autoplay timer', () => {
  const timers = fakeTimers();
  const carousel = createCarouselController({
    slideCount: 1,
    setInterval: timers.setInterval.bind(timers),
    clearInterval: timers.clearInterval.bind(timers)
  });
  assert.equal(timers.running, false);
  carousel.dispose();
});

test('mount wires accessible controls, announces manual changes and pauses for focus or hover', () => {
  const fixture = carouselFixture();
  const timers = fakeTimers();
  const mountView = { ...fixture.view, setInterval: timers.setInterval.bind(timers), clearInterval: timers.clearInterval.bind(timers) };
  const carousel = mountCarousel(fixture.root, mountView);

  assert.equal(fixture.controls.hidden, false);
  assert.equal(fixture.dotsGroup.hidden, false);
  fixture.next.click();
  assert.equal(fixture.slides[0].active, false);
  assert.equal(fixture.slides[0].attributes['aria-hidden'], 'true');
  assert.equal(fixture.slides[1].active, true);
  assert.equal(fixture.slides[1].attributes['aria-hidden'], 'false');
  assert.equal(fixture.root.style.props['--showcase-i'], '1');
  assert.equal(fixture.slides[1].attributes['aria-label'], 'Screen 2 of 3');
  assert.equal(fixture.dots[1].attributes['aria-current'], 'true');
  assert.equal(fixture.counter.textContent, '2 / 3');
  assert.equal(fixture.status.textContent, 'Screen 2 of 3: Folders');

  fixture.root.emit('pointerenter');
  fixture.root.emit('focusin');
  fixture.root.emit('pointerleave');
  assert.equal(timers.running, false);
  fixture.root.emit('focusout', { relatedTarget: {} });
  assert.equal(timers.running, true);

  fixture.toggle.click();
  assert.equal(timers.running, false);
  assert.equal(fixture.toggle.attributes['aria-label'], 'Resume slideshow');
  assert.equal(fixture.toggle.attributes['aria-pressed'], 'true');
  assert.equal(fixture.toggle.children['[data-toggle-label]'].textContent, 'Resume');
  fixture.previous.click();
  assert.equal(fixture.slides[0].active, true);
  assert.equal(fixture.status.textContent, 'Screen 1 of 3: Entries');
  carousel.dispose();
});

test('mounted reduced-motion carousel starts paused but still exposes manual controls', () => {
  const fixture = carouselFixture(true);
  const timers = fakeTimers();
  const mountView = { ...fixture.view, setInterval: timers.setInterval.bind(timers), clearInterval: timers.clearInterval.bind(timers) };
  mountCarousel(fixture.root, mountView);

  assert.equal(timers.running, false);
  assert.equal(fixture.toggle.attributes['aria-label'], 'Resume slideshow');
  fixture.next.click();
  assert.equal(fixture.slides[1].active, true);
});

test('manual gallery never schedules rotation and still updates the active dot', () => {
  const fixture = carouselFixture();
  const timers = fakeTimers();
  fixture.root.hasAttribute = name => name === 'data-showcase-manual';
  fixture.view.setInterval = timers.setInterval.bind(timers);
  fixture.view.clearInterval = timers.clearInterval.bind(timers);
  const carousel = mountCarousel(fixture.root, fixture.view);
  fixture.dots[2].click();
  assert.equal(fixture.root.dataset.showcaseIndex, '2');
  assert.equal(fixture.dots[2].attributes['aria-current'], 'true');
  assert.equal(fixture.slides[2].active, true);
  assert.equal(fixture.slides[0].active, false);
  assert.equal(timers.running, false);
  carousel.dispose();
});

test('swiping across the gallery changes image and ignores small movements', () => {
  const fixture = carouselFixture();
  const stage = new FakeElement();
  fixture.root.children['.showcase-images'] = stage;
  fixture.root.hasAttribute = name => name === 'data-showcase-manual';
  fixture.view.setInterval = () => 1;
  fixture.view.clearInterval = () => {};
  const carousel = mountCarousel(fixture.root, fixture.view);
  stage.emit('pointerdown', { clientX: 200 });
  stage.emit('pointerup', { clientX: 190 });
  assert.equal(fixture.root.dataset.showcaseIndex, '0');
  stage.emit('pointerdown', { clientX: 200 });
  stage.emit('pointerup', { clientX: 100 });
  assert.equal(fixture.root.dataset.showcaseIndex, '1');
  stage.emit('pointerdown', { clientX: 100 });
  stage.emit('pointerup', { clientX: 200 });
  assert.equal(fixture.root.dataset.showcaseIndex, '0');
  carousel.dispose();
});

test('the entering screenshot slides from the side of the direction taken, and not on first paint', () => {
  const fixture = carouselFixture();
  const timers = fakeTimers();
  mountCarousel(fixture.root, { ...fixture.view, setInterval: timers.setInterval.bind(timers), clearInterval: timers.clearInterval.bind(timers) });
  const enter = i => fixture.slides[i].attributes['data-enter'];
  assert.equal(enter(0), undefined);
  fixture.next.click();
  assert.equal(enter(1), 'next');
  fixture.previous.click();
  assert.equal(enter(0), 'previous');
  assert.equal(enter(1), undefined);
  fixture.previous.click(); // da primeira para a última: continua a ser «anterior»
  assert.equal(enter(2), 'previous');
});
