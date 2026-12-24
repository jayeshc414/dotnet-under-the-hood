export function listen(component) {
  const tell = () => component.invokeMethodAsync('OnResize', window.innerWidth);
  window.addEventListener('resize', tell);
  return { stop: () => window.removeEventListener('resize', tell) };
}
