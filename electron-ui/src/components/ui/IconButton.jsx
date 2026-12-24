import { forwardRef } from 'react';
import Button from './Button';

/**
 * A button that is only an icon. `label` is required: it is the button's name for screen readers and
 * its tooltip for everyone else. Everything else is as for Button.
 */
const IconButton = forwardRef(function IconButton({ label, variant = 'ghost', ...props }, ref) {
  return <Button ref={ref} variant={variant} aria-label={label} title={label} {...props} />;
});

export default IconButton;
