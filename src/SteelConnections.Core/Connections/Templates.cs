using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Core.Connections;

/// <summary>A connection template of Advance Steel.</summary>
/// <param name="Type">Name of the connection type here that calculates it, or null if nothing does.</param>
/// <param name="Limits">For which joints it is calculated.</param>
public sealed record Template(string Category, string Id, string Name, string? Type, string Limits)
{
    public string Calculation => Type is null ? "not yet calculated" : $"calculated by {Type}: {Limits}";
}

/// <summary>
/// The 206 templates of the Connection Vault of Advance Steel 2025, by name only, with what this program calculates.
/// One line each: internal name, name on screen, and if calculated the type and its limits.
/// </summary>
public static class Templates
{
    public static IReadOnlyList<Template> All { get; } = Read().ToList();

    private static IEnumerable<Template> Read()
    {
        string category = "";
        foreach (string line in List.Split('\n').Select(l => l.Trim()).Where(l => l != ""))
        {
            if (line.StartsWith("# ", StringComparison.Ordinal)) { category = line.Substring(2); continue; }
            var p = line.Split('|');
            yield return new Template(category, p[0], p[1], p.Length > 2 ? p[2] : null, p.Length > 3 ? p[3] : "");
        }
    }

    private const string List = @"
# Plates at beam
BasePlate|Base plate|Column base plate|hollow columns only, pinned
TubeBasePlate|Tube base plate|Column base plate|square and rectangular tubes, pinned
CornerBasePlate|Corner base plate
HDBoltCageU|Bolt Cage
GroundingJointBolted|Base plate with traverse, bolted
BasePlateCut|Base plate cut
CapPlate|End plate
Stiffener|Stiffener
StiffenerUCS|Stiffener UCS
StiffenerBoxColumn|Stiffener box Column
BindingPlatesNew|Binding plates
# Column - Beam
FlangeHaunch|Knee of frame bolted, with haunch
SimpleEndWeakHaunch|Knee of frame at web, with haunch
HaunchPlateFlange|Knee of frame with plate haunch and end plate
HaunchPlateWeb|Knee of frame at web with plate haunch and end plate
SimpleEndStiffHaunchNwEx|Cross connection with haunch from a profile
SimpleEndWeak2Haunch|Knee of frame at web, with two haunches
ColumnBeamSeatAngle|Column Beam Seat Angle
ColumnBeamSeatT|Column Beam Seat T
Seated_Beam_Conn|Seated beam connection
BeamSeatT|Beam Seat T
MomentConnection|Moment connection
MomentFlangePlate|Moment flange plates|Moment: flange plates|beam to beam, with a header plate for the shear
MomentFlangeT|Moment flange T
GableWallEndPlate|Gable wall end plate|Cap plate|hollow column under a level beam
PostDoubleBeam|Post double beam
MiddleGableColumn|Middle gable column
H_frame_Giebel|Pin-ended column
Giebelstda|Pin-ended column, constant length
PinEnded_Column|Both beams are bolted to folded section
# Beam end to end
ApexSingleHaunch|Apex haunch
ApexDoubleHaunch|Double apex haunch
FrontPlateSplice|Front plate splice
EndEndPlate1_Asym|Front plate splice variable, reference beam
CrankedBeamToBeam|Cranked beam to beam
SpliceJoint|Splice joint
MomentColumnSplice|Moment column splice
PfStB_DSTV_U_FREEP|Purlin splice using channels
# Platform beams
USClipAngle|Clip angle|Clip angle|beam to the web of a beam, or to the flange of an I or H column that runs on; two bolted angles
USClipAngleSkewed|Clip angle - Skewed
DoubleSideClipAngle|Double side clip angle
HF_DStV_IW_IS|Double-sided clip angle + end plate
SingleSideEndPlate|Single side end plate|Header plate|beam to beam, square
MomentEndPlate|Moment end plate|Moment end plate|beam to the flange of an I or H column that runs on, no stiffeners
MomentEPExtension|Extended Moment end plate|Moment end plate|beam to the flange of an I or H column that runs on, no stiffeners
MomentConnBeam2Beam|Moment Connection Beam to Beam
DoubleSideEndPlate|Double side end plate with safety bolt
PlatformPlate|Platform plate
PlatformT|Platform T|Platform T|beam to beam, square; T cut from a section or welded from plates
EndPlate_Asym|End plate at flange, reference beam
EndEndPlate_Asym|Two end plates, reference beam
ShearPlateNew|Shear plate|Fin plate|beam to beam, square
ShearSplicePlate|Shear splice plate
ThroughPlate|Through plate
# General bracings
BracingToPlate|Gusset plate to column and base plate
SingleGusset|Gusset plate at one diagonal
DoubleGusset|Gusset plate for 2 diagonals
TripleGusset|Gusset plate for 3 diagonals
FlatBracing1|Flat bracing with tension bolt
FlatBracing2|Flat bracing with tension bolt and base plate
FlatBracing3|Flat bracing with tension bolt - 2 diagonals
IBracingSinglePlate|Bracing I Splice Plates Single
IBracingPlateAddObj|Bracing I Splice Plates Add Obj
IBracingDoublePlate|Bracing I Splice Plates Double
IBracingSingleAngle|Bracing I Splice Angle Single
IBracingAngleAddObj|Bracing I Splice Angle Add Obj
IBracingDoubleAngle|Bracing I Splice Angle Double
BracingFullSimple|I Bracing Splice Full Gusset Simple
BracingFullAddObject|I Bracing Splice Full Gusset Additional Object
BracingFullDouble|I Bracing Splice Full Gusset Double
FourDiag_MiddleGusset_New|Four diagonals - Middle gusset plate
MiddleGusset|Gusset plate in center
NewAngleBracing|Gusset plate and 2 angles
Hall_frame_bracingmiddle|Angle bracing - same direction
OverlappingAngle|Overlapping angle
OverlappingFlat|Overlapping flat
DirectBolt|Direct bolt
# Tube connections
HssBracingComplex|Tube connection with sandwich plates - additional object
HssBracingSimple|Tube connection with sandwich plates
HSSBracing2Diag|Tube connection with sandwich plates - 2 diagonals
HSSBracing3Diag|Tube connection with sandwich plates - 3 diagonals
HSSMiddleBracing|Tube connection middle with sandwich plates
SingleTubeBracingGT|Single Tube Brace Gusset
DoubleTubeBracingGT|Double Tube Brace Gusset
TripleTubeBracingGT|Triple Tube Brace Gusset
SingleTubeBracingGKT|Single Tube Brace Gusset & Kidney hole
DoubleTubeBracingGKT|Double Tube Brace Gusset & Kidney hole
TripleTubeBracingGKT|Triple Tube Brace Gusset & Kidney hole
SingleTubeBracingAT|Single Tube Brace Angle
DoubleTubeBracingAT|Double Tube Brace Angle
TripleTubeBracingAT|Triple Tube Brace Angle
SingleTubeBracingAKT|Single Tube Brace Angle & Kidney hole
DoubleTubeBracingAKT|Double Tube Brace Angle & Kidney hole
TripleTubeBracingAKT|Triple Tube Brace Angle & Kidney hole
HssAngleBracing|Tube angle bracing
HssPlateBracing|Tube plate bracing
HssFoldedBracing|Tube connection with folded cleat
TubeAngleSpliceSingle|Tube Angle Splice Single
TubeAngleSpliceAddObject|Tube Angle Splice Additional Object
TubeAngleSpliceDouble|Tube Angle Splice Double
HR_CompPipes_pl|Tube connection with end plate
HR_Comppipes_Pl_both|Tube connection with end plate, both sides
BeamPlate_ButtStrap|Tube to plate connection
TubeEndToEnd|Tube end to end
H_Flange_ConnectionS|Pipe connection with straps
H_Flange_ConnectionT|Base Joint for pipes
# Turnbuckle bracings
WindBracingAG1|Wind Bracing AG1
WindBracingAX1|Wind Bracing AX1
WindBracingBracket1|Wind Bracing with Bracket1
WindBracingAG2|Wind Bracing AG2
WindBracingAX2|Wind Bracing AX2
WindBracingBracket2|Wind Bracing with Bracket2
TensionRods|Tension rods
TurnbuckleGusset|Turnbuckle gusset bracing
TurnbuckleDirectBolted|Turnbuckle direct bolted bracing
# Purlins & Cold rolled
PurlinConnection|Purlin connection
PurlinConnWithPlate|Purlin connection with plate
TwoPurlinsWithBolts|Two purlins with bolts
verticalpurlinplate|Vertical purlin plate
SinglePurlinPlate|Single purlin plate
SinglePurlinHip|Single purlin hip
DbPurlinSplicePlate|Double purlin splice plate connection
DbPurlinHip|Double purlin hip
LapPurlinPlate|Lap purlin plate
LapPurlinDirectBolt|Lap purlin direct bolted
SingleEBPlateEndplate|Single Eaves Beam Bracket from Plate with End Plate
DoubleEBPlateEndplate|Double Eaves Beam Bracket from Plate with End Plate
TrimmerCleatAngle|Trimmer Base Cleat Angle
TrimmerCleatPlate|Trimmer Base Cleat Folded Plate
SideRailAntiSag|Side Rail Anti Sag
SideRailSagRod|Side Rail Sag Rod And Tube
RoofAntiSag|Roof Anti Sag
RoofSagRod|Roof Sag Rod And Tube
ApexTieAntiSag|Apex Tie - Anti Sag
ApexTieSagRod|Apex Tie - Sag Rod
# Miscellaneous
AnchorBasePlate|Stair Anchor Base Plate
AnchorAngle|Stair Anchor Angle
RailingJointHandrail|Railing joint handrail
StairEndplateTop|Stair - End Plate With Cope
StairAngleTop|Stair - Angle at the top
RailingAnchor|Railing post connection
EndPlateWithBolts|End plate with bolts
SERoofOpeningSide|Structural element roof opening side
SERoofOpeningMiddle|Structural element roof opening middle
StabilizerPlate|Stabilizer plate
JoistSeatBottom|Joist seat
BoltingGauge|Bolting on gauge lines
BoltingGauge2|Bolting on gauge lines, 2 profiles
Embed_BeamSeat|Embed Beam Seat
EmbedPlate_ClipAngle|Embed Plate-ClipAngle
FitterJoint2|Miter
PunchMarks|Punch marks
GeneralPunchMarks|General punch marks
SideRailConn_Bolts|SideRail connection bolts
siderails1|Side rails outside
# Fabricator specific macros
anzbridging|ANZ Bridging
ANZPurlinAcc|Purlin Accesories
NonContPurlinPlate|Non-Continuous purlin - Cleat from plate
AstCADSTrimmerSingle|UK Cold Rolled Trimmer connection - Single
AstCADSTrimmerDouble|UK Cold Rolled Trimmer connection - Double
AstCADSMezzFloorInset|Mezzanine Floor - Inset
UK2_FloorBeam_InsetSingle|Cold Rolled Floor Beam, Inset - Cleat from Supplier
UK2_FloorBeam_InsetDouble|Cold Rolled Floor Beam, Inset, Double - Cleat from Supplier
UK2_CR_FB_1_Oversail_StdCleat|Cold Rolled Floor Beam, Oversail, Single - Cleat from Supplier
UK2_CR_FB_2_Oversail_StdCleat|Cold Rolled Floor Beam, Oversail, Double - Cleat from Supplier
AstCADSAyrshireSideRail|Ayrshire - Side Rail Anti-Sag System
AstCADSAyrshireRoof|Ayrshire - Roof Anti-Sag System
AstCADSAyrshireApexTie|Ayrshire - Roof Apex Tie
UK2_FloorBeam_ColBracketSingle|SwageBeam to Post, Single - Cleat from Supplier
UK2_FloorBeam_ColBracketDouble|SwageBeam to Post, Double - Cleat from Supplier
AstCADSHiSpanSideRail|Hi-Span - Side rail anti-sag system
AstCADSHiSpanRoof|Hi-Span - Roof anti-sag system
AstCADSHiSpanApexTie|Hi-Span - Roof apex tie
AstCADSHiSpanVRatColumn|Hi-Span - Vertical rail at column
UK2_MconSideRailAntiSag|Kingspan UK - Side rail anti-sag system
UK2_MconRoofAntiSag|Kingspan UK - Roof anti-sag system
UK2_MconRoofApexTie|Kingspan UK - Roof apex tie
AstCADSMetsecSideRail|Metsec - Side rail anti-sag system
AstCADSMetsecRoof|Metsec - Roof anti-sag system
AstCADSMetsecApexTie|Metsec - Roof apex tie
AstCADSMetsecVRatColumn|Metsec - Vertical rail at column
AstCADSMetsecLattice|Metsec - Lattice macro
AstCADSSSLSide|Structural Sections Ltd - Side rail anti-sag system
AstCADSSSLRoof|Structural Sections Ltd - Roof anti-sag system
AstCADSSSLApex|Structural Sections Ltd - Roof apex tie
AstCADSSSLVRC|Structural Sections Ltd - Vertical Rail at Column
AstCADSTegralSideRail|Tegral - Side Rail Anti-Sag System
AstCADSTegralRoof|Tegral - Roof Anti-Sag System
AstCADSTegralApexTie|Tegral - Roof Apex Tie
# Old - Not updated anymore
PurlinPlCont|Purlin plate
PurlinPlSp|Purlin plate - splice
SinglePurlinPlateCleat|Single Purlin Plate Cleat
SinglePurlinStandardCleat|Single Purlin Standard Cleat
SinglePurlinTeeCleat|Single Purlin Tee Cleat
SinglePurlinHipCentrePlate|Single Purlin Hip Centre Plate
DoublePurlinPlateCleat|Double Purlin Plate Cleat
DoublePurlinStandardCleat|Double Purlin Standard Cleat
DoublePurlinTeeCleat|Double Purlin Tee Cleat
DoublePurlinHip|Double Purlin Hip
UK2_GDEavesBeamJointPEP|Cold Rolled EB, Double - Bracket from Plate with Endplate
UK2_GSEavesBeamJointPEP|Cold Rolled EB, Single - Bracket from Plate with Endplate
AstCADSTrimmerBase|UK Cold Rolled Trimmer connection - Base
Wind_Bracing_SVK|Type SVK-tab plates with slot, rd steel, 1 weld stud
Wind_Bracing_SVbb|Type SV- tab plates with slot, rd steel, 1weld stud, b-b
Wind_Bracing_SVpp|Type SV-tab plates with slot, rd steel, w weld stud, p-p
Wind_Bracing_SVbp|Type SV- tab plates with slot, rd steel, 1 weld stud,b-p
";
}
