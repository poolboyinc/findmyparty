import { ApiConstants } from './api';

/**
 * The legal and help pages, served by the FindMyParty API and opened in the in-app browser.
 * The same addresses go in App Store Connect (privacy policy URL, support URL).
 */
export const TermsUrl = `${ApiConstants.GatewayBaseUrl}/terms`;
export const PrivacyUrl = `${ApiConstants.GatewayBaseUrl}/privacy`;
export const SupportUrl = `${ApiConstants.GatewayBaseUrl}/support`;
