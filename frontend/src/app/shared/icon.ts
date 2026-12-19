import { Component, input } from '@angular/core';
import {
  LucideArrowDownToLine as ArrowDownToLine,
  LucideArrowRight as ArrowRight,
  LucideBanknote as Banknote,
  LucideBuildingComplex as Building2,
  LucideCalendarDays as CalendarDays,
  LucideCheck as Check,
  LucideChevronLeft as ChevronLeft,
  LucideChevronRight as ChevronRight,
  LucideInfo as CircleAlert,
  LucideClipboardList as ClipboardList,
  LucideClock3 as Clock3,
  LucideEye as Eye,
  LucideEyeOff as EyeOff,
  LucideFileClock as FileClock,
  LucideFileText as FileText,
  LucideFolderOpen as FolderOpen,
  LucideHouse as House,
  LucideLayoutDashboard as LayoutDashboard,
  LucideLoaderCircle as LoaderCircle,
  LucideLogOut as LogOut,
  LucideMapPin as MapPin,
  LucideMenu as Menu,
  LucideMessageCircle as MessageCircle,
  LucidePlus as Plus,
  LucideReceipt as Receipt,
  LucideSearch as Search,
  LucideShieldCheck as ShieldCheck,
  LucideUpload as Upload,
  LucideUsers as Users,
  LucideWallet as Wallet,
  LucideX as X,
  LucideDynamicIcon,
} from '@lucide/angular';

const icons = {
  ArrowDownToLine, ArrowRight, Banknote, Building2, CalendarDays, Check, ChevronLeft, ChevronRight, CircleAlert,
  ClipboardList, Clock3, Eye, EyeOff, FileClock, FileText, FolderOpen, House, LayoutDashboard, LoaderCircle,
  LogOut, MapPin, Menu, MessageCircle, Plus, Receipt, Search, ShieldCheck, Upload, Users, Wallet, X,
};
export type IconName = keyof typeof icons;

@Component({
  selector: 'rf-icon', imports: [LucideDynamicIcon],
  template: '<svg aria-hidden="true" [lucideIcon]="icons[name()]" [size]="size()" [strokeWidth]="1.8"></svg>',
  host: { class: 'inline-flex shrink-0 items-center justify-center align-middle' },
})
export class Icon {
  readonly name = input.required<IconName>();
  readonly size = input(20);
  protected readonly icons = icons;
}

