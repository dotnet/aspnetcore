// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

const dataPermanentAttributeName = 'data-permanent';
const dynamicallyPermanentElements = new WeakSet<Element>();

export function markAsDataPermanentElement(element: Element): void {
  dynamicallyPermanentElements.add(element);
}

export function isDynamicallyPermanentElement(elem: Element): boolean {
  return dynamicallyPermanentElements.has(elem);
}

export function isDataPermanentElement(elem: Element): boolean {
  return elem.hasAttribute(dataPermanentAttributeName);
}

export function cannotMergeDueToDataPermanentAttributes(elementA: Element, elementB: Element) {
  const dataPermanentAttributeValueA = elementA.getAttribute(dataPermanentAttributeName);
  const dataPermanentAttributeValueB = elementB.getAttribute(dataPermanentAttributeName);

  if (dataPermanentAttributeValueA !== null || dataPermanentAttributeValueB !== null) {
    return dataPermanentAttributeValueA !== dataPermanentAttributeValueB;
  }

  if (isDynamicallyPermanentElement(elementA)) {
    return elementA.id !== elementB.id;
  }

  return dataPermanentAttributeValueA !== dataPermanentAttributeValueB;
}
